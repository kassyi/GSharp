using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles method invocation syntax nodes into target dialect function calls,
/// coordinating with BCL intrinsic mappings and GPU macro expansions before defaulting to standard call emission.
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class InvocationExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<InvocationExpressionSyntax>
{
    /// <summary>The CURI0003 text for an extension method call of a device function that suspends at a barrier.</summary>
    public const string SuspendingExtensionCall = "extension method call of a device function that reaches a barrier";

    /// <summary>
    /// Reports <see cref="SuspendingExtensionCall"/> and returns <see langword="true"/> when <paramref name="extension"/>
    /// reaches a barrier: a suspending call passes its frame after the arguments of the static call (lowering, both
    /// dialects alike), which the reduced form does not have. Only a call is decided here (CURI0003); a reduced
    /// extension method group without a call is CURI0062 (<c>SuspendingCallReference.FailIfReferencedWithoutCall</c>).
    /// </summary>
    internal static bool FailIfSuspendingExtension(SyntaxNode node, IMethodSymbol extension, ref TranspileContext context)
    {
        if (!SuspensionAnalysis.IsSuspendingFunction(extension, context.Query.SemanticModel.Compilation))
        {
            return false;
        }

        context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, SuspendingExtensionCall);
        return true;
    }

    /// <inheritdoc />
    public override void Transpile(InvocationExpressionSyntax node, ref TranspileContext context)
    {
        if (node.Expression is IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.SuspendingCall.ResumeCall })
        {
            TranspileResumeCall(node, ref context);
            return;
        }

        // The test of a lowered user-defined && or ||: <operator false or true>([&]<left temporary>)
        if (node.Expression is IdentifierNameSyntax { Identifier.ValueText: CuriusInternalNames.Lowering.TruthTest })
        {
            var test = OperatorMacroSyntax.GetTruthTest(node, context.Query.SemanticModel)
                       ?? throw new InvalidOperationException(
                           "Curius: internal error: a truth test without its operator (please report this Curius bug).");
            MacroRules.GpuOperatorMacroTranspiler.AppendTruthTestCall(
                test,
                OperatorMacroCallPlanner.IsPassedByReference(test.Parameters[0]),
                node.ArgumentList.Arguments[0].Expression,
                static (argument, ref ctx) => ctx.Visitor.Visit(argument),
                ref context
            );
            return;
        }

        if (context.Query.SemanticModel.GetSymbol(node) is IMethodSymbol symbol)
        {
            // C# removes the call of a partial method without an implementing declaration, or of a [Conditional]
            // method whose symbols are not defined, arguments included; a call that is not a whole statement (the body
            // of an expression-bodied lambda or local function, a for incrementor) leaves an expression that does
            // nothing (#1424)
            if (RemovedCalls.GetUserTree(node, context.Query.SemanticModel) is { } tree &&
                RemovedCalls.IsRemoved(symbol, tree))
            {
                context.Emitter.Writer.Append("((void)0)");
                return;
            }

            // Before the custom rules, which write the warp intrinsics
            StructMemberSuspendingCall.FailIfInStructMember(node, symbol, ref context);
            if (TryTranspileCustomInvocation(node, symbol, ref context))
            {
                return;
            }

            TranspileStandardInvocation(node, symbol, ref context);
            return;
        }

        TranspileUntypedInvocation(node, ref context);
    }

    private static bool TryTranspileCustomInvocation(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        ref TranspileContext context)
    {
        foreach (var rule in context.RuleRegistry.InvocationRules)
        {
            if (rule.TryTranspile(node, ref context, symbol))
            {
                return true;
            }
        }

        return false;
    }

    private static void TranspileStandardInvocation(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        ref TranspileContext context)
    {
        if (symbol.ReducedFrom is { } extension &&
            node.Expression.UnwrapParentheses() is MemberAccessExpressionSyntax access &&
            CppNameResolver.IsEmittedDeviceFunction(extension, context.Emitter.Dialect))
        {
            var receiverPlan = ReceiverPlanner.PlanExtensionCall(access.Expression, extension,
                context.Query.SemanticModel);
            TranspileReceiverCall(node, symbol, extension, in receiverPlan, ref context);
            return;
        }

        if (!symbol.IsStatic && symbol.ReducedFrom == null &&
            CppNameResolver.IsEmittedDeviceFunction(symbol, context.Emitter.Dialect))
        {
            var receiverPlan = ReceiverPlanner.PlanInstanceCall(node, symbol, ref context);
            TranspileReceiverCall(node, symbol, symbol, in receiverPlan, ref context);
            return;
        }

        // The native stack form runs a warp collective through the prelude and passes the frame of a call that
        // reaches one (StackWarpEmitter)
        var stackWarp = StackWarpEmitter.Plan(node, symbol, ref context);

        // A method with no device definition (of the project, #891, or one the dialect does not map) would be
        // called by a name nothing defines
        // [WHY] Unsupported targets are either static or not emitted as instance device functions (those route to
        // TranspileReceiverCall above), so there is no receiver pointer expression to transform.
        if (stackWarp.Kind != StackWarpCallKind.Collective &&
            CallTargetEmitter.TryReplaceCall(node, symbol, ref context))
        {
            return;
        }

        StructOrdering.RegisterUsedStructIfApplicable(symbol.ReturnType, ref context);
        var convertArguments = CallTargetClassifier.ConvertsArguments(symbol, context.Emitter.Dialect);
        var checks = PlanArgumentChecks(symbol, node.ArgumentList.Arguments, ref context);
        var delegateExpression = DelegateInvocation.GetDelegateExpression(node, symbol, context.Query.SemanticModel);
        var delegateSite = PlanDelegateSite(node, symbol, delegateExpression, ref context);

        // The delegate is the first operand of its call: C# reads it before the arguments, and an argument that writes
        // the variable that holds it (p((p = Negate)(2)), p(Change()) where Change assigns p) or that is evaluated before
        // another one (the arguments are moved into temporaries in the C# order) must not change which delegate is called.
        // BeginReceiverCall declares the delegate first, like the receiver of an extension call, when they interfere
        var delegateOperand = DelegateInvocation.IsDelegateInvoke(symbol) && node.Expression is not MemberBindingExpressionSyntax
            ? new ReceiverPlan(ReceiverForm.Value, delegateExpression, default, CopyType: null, ReadOnlyCallee: true)
            : default;
        using var sequence = delegateOperand.Expression is not null
            ? EvaluationOrder.BeginReceiverCall(ref context, node, in delegateOperand, node.ArgumentList.Arguments, symbol)
            : EvaluationOrder.BeginCall(ref context, node, node.ArgumentList.Arguments, symbol, GetReceiver(node, symbol),
                spillAll: false);
        if (stackWarp.Kind == StackWarpCallKind.Collective)
        {
            context.Emitter.Writer.Append(stackWarp.Function);
        }
        else
        {
            // delegate.Invoke(x) is the call delegate(x): Roslyn binds both to the Invoke method of the delegate type
            // (Binder_Invocation.BindDelegateInvocation), and a delegate value has no member of that name in C++
            if (delegateSite is not null)
            {
                // The delegate that may be null is tested in the call, after its arguments (C# throws at the call)
                context.Emitter.Writer.Append(CuriusInternalNames.Prelude.DelegateCall);
                using (context.Emitter.Writer.Parentheses())
                {
                    AppendDelegate(in sequence, in delegateOperand, delegateExpression, ref context);
                }
            }
            else
            {
                AppendDelegate(in sequence, in delegateOperand, delegateExpression, ref context);
            }
        }

        using (context.Emitter.Writer.Parentheses())
        {
            if (delegateSite is { } site)
            {
                NullCheckSiteWriter.AppendSite(context.Emitter.Writer, site);
                context.Emitter.Writer.AppendIf(symbol.Parameters.Length > 0, ", ");
            }

            // [WHY] The scope argument of Warp.ActiveMask(ActiveMaskScope) names what the call gives up on the GPU: the
            // CPU returns the value of Warp.ActiveMask(), and the prelude entry has no parameter for it (the CUDA rule
            // drops it too)
            var dropsScope = stackWarp.Kind == StackWarpCallKind.Collective &&
                             SyncIntrinsicClassifier.IsWarpActiveMask(symbol);
            if (stackWarp.Kind == StackWarpCallKind.Collective)
            {
                StackWarpEmitter.AppendCollectivePrefix(in stackWarp, !dropsScope && symbol.Parameters.Length > 0,
                    ref context);
            }

            if (!dropsScope)
            {
                TranspileArguments(symbol, node, in sequence, ref context, convertArguments, checks);
            }

            DynamicSharedMemoryEmitter.AppendTableArgument(node, symbol, ref context);
            IterationMaskEmitter.AppendArgument(node, symbol,
                symbol.Parameters.Length > 0 ||
                DynamicSharedMemoryEmitter.TakesTable(symbol, context.Emitter.Dialect, context.Query.SemanticModel.Compilation),
                ref context);
            if (stackWarp.Kind == StackWarpCallKind.FrameCall)
            {
                StackWarpEmitter.AppendFrameArgument(in stackWarp, symbol.Parameters.Length > 0, ref context);
            }
        }
    }

    // The delegate of a call: its temporary when it was declared before the arguments, the expression as written otherwise
    private static void AppendDelegate(
        in EvaluationOrder.CallSequence sequence,
        in ReceiverPlan delegateOperand,
        ExpressionSyntax delegateExpression,
        ref TranspileContext context)
    {
        if (delegateOperand.Expression is not null)
        {
            sequence.AppendReceiver(in delegateOperand, ref context);
        }
        else
        {
            context.Visitor.Visit(delegateExpression);
        }
    }

    // The place of the null check of the delegate that a call invokes (DelegateNullCheck), null when the call needs none.
    // A call through ?. is checked by its conditional access
    private static NullCheckSite? PlanDelegateSite(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        ExpressionSyntax delegateExpression,
        ref TranspileContext context) =>
        DelegateInvocation.IsDelegateInvoke(symbol) &&
        node.Expression is not MemberBindingExpressionSyntax &&
        DelegateNullCheck.NeedsCheck(delegateExpression, context.Query.SemanticModel)
            ? ArrayNullCheckEmitter.PlanSite(delegateExpression, null, DelegateNullCheck.SiteMessage,
                DelegateNullCheck.TrapKind, ref context)
            : null;

    // The check of each argument of a call of a device function that the parameter's nullable annotation asks for
    // (#1409): the callee reads a non-nullable array parameter without a check, so the caller checks what it has not
    // proven. Empty for any other callee
    private static ImmutableArray<ArgumentCheck> PlanArgumentChecks(IMethodSymbol callee,
        SeparatedSyntaxList<ArgumentSyntax> arguments, ref TranspileContext context)
    {
        if (!CppNameResolver.IsEmittedDeviceFunction(callee, context.Emitter.Dialect) || callee.IsExtensionMethod ||
            !NonNullProof.ChecksArguments(callee))
        {
            return ImmutableArray<ArgumentCheck>.Empty;
        }

        var checks = ImmutableArray.CreateBuilder<ArgumentCheck>(arguments.Count);
        for (var j = 0; j < arguments.Count; j++)
        {
            checks.Add(callee.FindParameter(arguments, j) is { } parameter
                ? ArgumentNullCheckEmitter.PlanArgument(arguments[j].Expression, parameter, ref context)
                : ArgumentCheck.None);
        }

        return checks.MoveToImmutable();
    }

    // <function>(<receiver>, <arguments>): the call x.M(a) (or implicit M(a)) of an emitted struct instance
    // [GpuDeviceFunction] or reduced [GpuDeviceFunction] extension method is emitted as a free C++ function whose first
    // parameter is the receiver. When the receiver and arguments interfere, BeginReceiverCall sequences them in C# order.
    private static void TranspileReceiverCall(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        IMethodSymbol callee,
        in ReceiverPlan receiver,
        ref TranspileContext context)
    {
        if (symbol.ReducedFrom != null && FailIfSuspendingExtension(node, callee, ref context))
        {
            return;
        }

        var checks = PlanArgumentChecks(callee, node.ArgumentList.Arguments, ref context);
        StructOrdering.RegisterUsedStructIfApplicable(symbol.ReturnType, ref context);
        if (UnalignedReceiverEmitter.TryPlanCall(node, callee, in receiver, ref context, out var unaligned))
        {
            TranspileUnalignedReceiverCall(node, symbol, callee, in unaligned, checks, ref context);
            return;
        }

        using var sequence = EvaluationOrder.BeginReceiverCall(ref context, node, in receiver, node.ArgumentList.Arguments,
            symbol);
        CppNameResolver.AppendSymbolName(callee, ref context);
        using (context.Emitter.Writer.Parentheses())
        {
            sequence.AppendReceiver(in receiver, ref context);
            AppendReceiverCallArguments(node, symbol, callee, in sequence, checks, ref context);
        }
    }

    // ([&]() { auto&& <s> = <aligned struct>; <argument temporaries> <copy and guard (BeginCall)>
    // [auto <r> = ]<function>(&<c>, <arguments>); [<guard>.__curius_store();] [return <r>;] }()): the call on an aligned copy
    // of a receiver at an unaligned offset of a packed struct (UnalignedReceiverEmitter); the copy of a readonly
    // receiver comes before the argument temporaries
    private static void TranspileUnalignedReceiverCall(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        IMethodSymbol callee,
        in UnalignedReceiver plan,
        ImmutableArray<ArgumentCheck> checks,
        ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.ImmediatelyInvokedLambda())
        {
            // The defensive copy of a readonly receiver is taken when C# evaluates the receiver, before the arguments
            var location = UnalignedReceiverEmitter.Bind(ref context, in plan);
            var copy = plan.CopiesFirst
                ? UnalignedReceiverEmitter.BeginCall(ref context, in plan, in location)
                : default;
            using var sequence = EvaluationOrder.DeclareArguments(ref context, node.ArgumentList.Arguments, symbol);
            if (!plan.CopiesFirst)
            {
                copy = UnalignedReceiverEmitter.BeginCall(ref context, in plan, in location);
            }

            var result = -1;
            if (!symbol.ReturnsVoid)
            {
                if (plan.WritesBack)
                {
                    result = EvaluationOrder.BeginDeclaration(ref context);
                }
                else
                {
                    writer.Append("return ");
                }
            }

            CppNameResolver.AppendSymbolName(callee, ref context);
            using (writer.Parentheses())
            {
                writer.Append('&');
                EvaluationOrder.AppendTempName(writer, copy.Copy);
                AppendReceiverCallArguments(node, symbol, callee, in sequence, checks, ref context);
            }

            writer.AppendLine(";");
            UnalignedReceiverEmitter.EndCall(ref context, in plan, in copy);
            if (result >= 0)
            {
                writer.Append("return ");
                EvaluationOrder.AppendTempName(writer, result);
                writer.AppendLine(";");
            }
        }
    }

    // , <arguments>[, <shared memory table>][, <iteration mask>] after the receiver of a receiver call
    private static void AppendReceiverCallArguments(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        IMethodSymbol callee,
        in EvaluationOrder.CallSequence sequence,
        ImmutableArray<ArgumentCheck> checks,
        ref TranspileContext context)
    {
        context.Emitter.Writer.AppendIf(symbol.Parameters.Length > 0, ",");
        TranspileArguments(symbol, node, in sequence, ref context, checks: checks);
        DynamicSharedMemoryEmitter.AppendTableArgument(node, callee, ref context);
        IterationMaskEmitter.AppendArgument(node, callee, hasPrecedingOperands: true, ref context);
    }

    // The receiver of an instance (or non-emitted reduced extension) call that stays on the standard invocation path.
    // [WHY] Emitted struct instance device functions and emitted [GpuDeviceFunction] extension methods route to
    // TranspileReceiverCall above; only un-emitted or intrinsic instance calls reach BeginCall here.
    private static ExpressionSyntax? GetReceiver(InvocationExpressionSyntax node, IMethodSymbol symbol) =>
        node.Expression.UnwrapParentheses() is MemberAccessExpressionSyntax access &&
        (!symbol.IsStatic || symbol.ReducedFrom != null)
            ? access.Expression
            : null;

    // __curius_resume(Foo(args), n[, target]) becomes Foo(args, &__curius_ctx->__curius_call_frame_n, __curius_root[, &target]):
    // the callee resumes from its frame and returns whether it completed.
    private static void TranspileResumeCall(InvocationExpressionSyntax node, ref TranspileContext context)
    {
        var arguments = node.ArgumentList.Arguments;
        if (arguments[0].Expression is not InvocationExpressionSyntax call ||
            arguments[1].Expression is not LiteralExpressionSyntax frameIndex ||
            context.Query.SemanticModel.GetSymbol(call) is not IMethodSymbol callee)
        {
            throw new InvalidOperationException("A lowered resume call does not wrap a call to a device function.");
        }

        // The frame and the resume protocol follow the static call. A reduced extension call is unsupported (CURI0003);
        // a suspending instance [GpuDeviceFunction] is already reported with CURI0066 at its declaration.
        if (callee.ReducedFrom != null)
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, call, SuspendingExtensionCall);
            context.Visitor.AppendUnsupportedPlaceholder(call);
            return;
        }

        if (!callee.IsStatic)
        {
            context.Visitor.AppendUnsupportedPlaceholder(call);
            return;
        }

        StructOrdering.RegisterUsedStructIfApplicable(callee.ReturnType, ref context);
        var checks = PlanArgumentChecks(callee, call.ArgumentList.Arguments, ref context);
        context.Visitor.Visit(call.Expression);
        using (context.Emitter.Writer.Parentheses())
        {
            // Lowering has evaluated the arguments into temporaries already (WarpInstructionRewriter.SpillArguments)
            TranspileArguments(callee, call, default, ref context, checks: checks);
            if (callee.Parameters.Length > 0)
            {
                context.Emitter.Writer.Append(',');
            }

            context.Emitter.Writer.Append(
                $"&{CuriusInternalNames.StateMachine.Context}->{CuriusInternalNames.SuspendingCall.CallFramePrefix}{frameIndex.Token.ValueText}");
            context.Emitter.Writer.Append(',');
            context.Emitter.Writer.Append(CuriusInternalNames.SuspendingCall.Root);

            if (arguments.Count > 2)
            {
                context.Emitter.Writer.Append(',');
                context.Emitter.Writer.Append("&");
                using (context.Emitter.Writer.Parentheses())
                {
                    context.Visitor.Visit(arguments[2].Expression);
                }
            }
        }
    }

    // A call that lowering synthesized (a prelude helper), as it is written; nameof and any other call without a method
    // never reach the output by name (CallTargetClassifier.ClassifyUntyped)
    private static void TranspileUntypedInvocation(
        InvocationExpressionSyntax node,
        ref TranspileContext context)
    {
        if (CallTargetEmitter.TryFailUntypedCall(node, ref context))
        {
            return;
        }

        var arguments = node.ArgumentList.Arguments;
        using var sequence = EvaluationOrder.BeginCall(ref context, node, arguments, callee: null, node.Expression,
            spillAll: false);
        context.Visitor.Visit(node.Expression);
        using (context.Emitter.Writer.Parentheses())
        {
            for (var i = 0; i < arguments.Count; i++)
            {
                sequence.AppendArgument(arguments[i], parameter: null, ref context);
                if (i < arguments.Count - 1)
                {
                    context.Emitter.Writer.Append(',');
                }
            }
        }
    }

    // The arguments in the order of the parameters, each the argument that C# binds to the parameter: the one that
    // names it, or the one at its position (a positional argument may follow a named one in its own position,
    // F(a: 1, 5)). A params parameter takes every argument it binds; an omitted optional parameter takes its default
    // value
    private static void TranspileArguments(
        IMethodSymbol callee,
        InvocationExpressionSyntax call,
        in EvaluationOrder.CallSequence sequence,
        ref TranspileContext context,
        bool convertArguments = false,
        ImmutableArray<ArgumentCheck> checks = default)
    {
        var arguments = call.ArgumentList.Arguments;
        var parameters = callee.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var hasArgument = false;
            for (var j = 0; j < arguments.Count; j++)
            {
                if (callee.FindParameter(arguments, j)?.Ordinal != i)
                {
                    continue;
                }

                context.Emitter.Writer.AppendIf(hasArgument, ",");
                // The argument itself, or the temporary it was evaluated into (an in or ref readonly parameter by
                // address), checked when the parameter's annotation asks for it
                var check = checks.IsDefaultOrEmpty ? ArgumentCheck.None : checks[j];
                if (check.Kind == ArgumentCheckKind.None)
                {
                    sequence.AppendArgument(arguments[j], parameter, ref context, convertArguments);
                }
                else
                {
                    context.Emitter.Writer.Append(ArgumentNullCheck.GetArgumentCheckHelper(check));
                    using (context.Emitter.Writer.Parentheses())
                    {
                        sequence.AppendArgument(arguments[j], parameter, ref context, convertArguments);
                        ArgumentNullCheckEmitter.AppendArgumentCheckTail(check, ref context);
                    }
                }

                hasArgument = true;
            }

            if (!hasArgument)
            {
                sequence.AppendOmittedArgument(parameter, PlanOmittedArgument(parameter, call, ref context), ref context);
            }

            if (i < parameters.Length - 1)
            {
                context.Emitter.Writer.Append(',');
            }
        }
    }

    // An optional parameter the call omits: the call site's value of a caller-info parameter, its default value, or for
    // [Optional] without one default(T), as C# passes. A params parameter without arguments takes nothing
    private static OmittedArgument PlanOmittedArgument(IParameterSymbol parameter, InvocationExpressionSyntax call,
        ref TranspileContext context) =>
        OmittedArgument.Plan(parameter, call, context.Query.SemanticModel, isMethodCall: true);
}
