namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Writes a call or a method group whose target <see cref="CallTargetClassifier"/> does not let the standard emission
/// name, and a user-defined operator without a device definition (<see cref="GpuCodeConstraints.GetOperatorProblem"/>):
/// a target that cannot be emitted reports its diagnostic (GSH0107, GSH0109, GSH0060, or GSH0002 and GSH0003 for an
/// invocation that binds to no method) and writes the placeholder, and a call of an intrinsic the dialect does not
/// implement becomes a runtime failure (GSH0054, which the analyzer reports), so the device code never names a function
/// or an operator that nothing defines.
/// </summary>
internal static class CallTargetEmitter
{
    /// <summary>
    /// Writes <paramref name="node"/>, a call of <paramref name="called"/> that reaches the standard emission, when its
    /// target cannot be named: the placeholder of a failure, or the runtime failure of an intrinsic the dialect does
    /// not implement.
    /// </summary>
    /// <returns>Whether it wrote the call.</returns>
    public static bool TryReplaceCall(SyntaxNode node, IMethodSymbol called, ref TranspileContext context) =>
        TryReplaceCall(
            node,
            called,
            CallTargetClassifier.Classify(called, node, context.Query.SemanticModel, context.Emitter.Dialect),
            ref context
        );

    /// <summary>
    /// Writes <paramref name="node"/> as <paramref name="plan"/>, the decision of <see cref="CallTargetClassifier"/>
    /// already made for the call (on the node of the user's source of a call that has no node of its own in a lowered
    /// tree), when its target cannot be named.
    /// </summary>
    /// <returns>Whether it wrote the call.</returns>
    public static bool TryReplaceCall(SyntaxNode node, IMethodSymbol called, CallTargetPlan plan,
        ref TranspileContext context)
    {
        if (plan.Kind != CallTargetKind.UnsupportedIntrinsic)
        {
            return TryFail(node, plan, ref context);
        }

        AppendRuntimeFailure(node, called, plan, ref context);
        return true;
    }

    /// <summary>
    /// Reports and writes the placeholder when <paramref name="node"/>, an invocation that binds to no method, is not a
    /// call that lowering synthesized (<see cref="CallTargetClassifier.ClassifyUntyped"/>); a call that C# cannot bind
    /// gets the placeholder only, as C# reports it.
    /// </summary>
    /// <returns>Whether it wrote the placeholder.</returns>
    public static bool TryFailUntypedCall(InvocationExpressionSyntax node, ref TranspileContext context)
    {
        var plan = CallTargetClassifier.ClassifyUntyped(node, context.Query.SemanticModel);
        if (plan.Kind == CallTargetKind.Synthesized)
        {
            return false;
        }

        if (plan.IsFailure)
        {
            context.Reporter.Fail(plan.Descriptor, node, plan.MessageArgs);
        }

        context.Visitor.AppendUnsupportedPlaceholder(node);
        return true;
    }

    /// <summary>
    /// Reports and writes the placeholder when <paramref name="node"/> names a method without calling it (a method
    /// group passed to a StackLinq stage or converted to a delegate) whose target cannot be emitted, or is an instance
    /// device function (which cannot form a delegate without boxing a receiver copy).
    /// </summary>
    /// <returns>Whether it reported and wrote the placeholder.</returns>
    public static bool TryFailMethodGroup(SyntaxNode node, ISymbol? symbol, ref TranspileContext context)
    {
        if (symbol is not IMethodSymbol method || !MethodGroupReference.Is(node, context.Query.SemanticModel))
        {
            return false;
        }

        if (TryFail(
                node,
                CallTargetClassifier.Classify(method, node, context.Query.SemanticModel, context.Emitter.Dialect),
                ref context))
        {
            return true;
        }

        if (CallTargetClassifier.IsUnsupportedInstanceMethodGroup(method, context.Emitter.Dialect))
        {
            context.Reporter.Fail(
                GSharpDiagnostics.UnsupportedSyntax,
                node,
                CallTargetClassifier.InstanceDeviceFunctionMethodGroup);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Writes the C++ name of <paramref name="symbol"/>, a device function that <paramref name="node"/> names without
    /// calling it (<c>Type.F</c>, <c>F&lt;int&gt;</c> for a function that does not use its type parameter), after the
    /// checks of a function that is named instead of called.
    /// </summary>
    /// <returns>Whether it wrote the name.</returns>
    public static bool TryAppendDeviceFunctionGroup(ExpressionSyntax node, ISymbol? symbol,
        ref TranspileContext context)
    {
        var dialect = context.Emitter.Dialect;
        if (symbol is not IMethodSymbol method || !CppNameResolver.IsEmittedDeviceFunction(method, dialect))
        {
            return false;
        }

        FailIfNamedWithoutCall(node, method, ref context);
        context.Emitter.Writer.AppendCppName(CppNameResolver.Resolve(method, method.Name, dialect));
        return true;
    }

    /// <summary>
    /// Reports the functions that only a call may name when <paramref name="node"/> names <paramref name="method"/>
    /// without calling it: one that reads dynamic shared memory, one that proves a value non-null, one that suspends.
    /// </summary>
    public static void FailIfNamedWithoutCall(ExpressionSyntax node, IMethodSymbol method,
        ref TranspileContext context)
    {
        DynamicSharedMemoryEmitter.FailIfReferencedWithoutCall(node, method, ref context);
        NonNullProofEmitter.FailIfReferencedWithoutCall(node, method, ref context);
        SuspendingCallReference.FailIfReferencedWithoutCall(node, method, ref context);
    }

    /// <summary>
    /// Reports GSH0060 at the operator and writes the placeholder when <paramref name="node"/>, a binary, unary,
    /// increment or decrement expression or a compound assignment, calls a user-defined operator that device code has
    /// no definition of.
    /// </summary>
    /// <returns>Whether it reported and wrote the placeholder.</returns>
    public static bool TryFailOperator(ExpressionSyntax node, ref TranspileContext context)
    {
        // The operator token of the user's expression, which the analyzer reports, also for a node of a lowered tree
        if (GpuCodeConstraints.GetUserDefinedOperator(node, context.Query.SemanticModel) is not var (method, written) ||
            GpuCodeConstraints.GetOperatorProblem(method, context.Emitter.Dialect) is not var (name, type))
        {
            return false;
        }

        context.Reporter.Fail(
            GSharpDiagnostics.UserDefinedOperatorNotSupported,
            GetOperatorToken(written).GetLocation(),
            name,
            type);
        context.Visitor.AppendUnsupportedPlaceholder(node);
        return true;
    }

    private static bool TryFail(SyntaxNode node, CallTargetPlan plan, ref TranspileContext context)
    {
        if (!plan.IsFailure)
        {
            return false;
        }

        context.Reporter.Fail(plan.Descriptor, plan.ReportAt ?? node, plan.MessageArgs);
        context.Visitor.AppendUnsupportedPlaceholder(node);
        return true;
    }

    // __gsharp_unsupported("<method> is not implemented by the <dialect> dialect")
    // (static_cast<void>(<arg0>),...,__gsharp_unsupported("<method> is not implemented by the <dialect> dialect"))
    // (static_cast<void>(<arg0>),...,__gsharp_unsupported("<message>"),__gsharp_type<<return type>>())
    // [WHY] C# evaluates the arguments left to right before the call, and the managed path does; the comma operator
    // sequences them the same way in C++. The dialect has no definition to pass them to, so each argument is
    // evaluated and discarded before the failure, and a call with a value gives the default of its type so the
    // surrounding expression still compiles.
    private static void AppendRuntimeFailure(
        SyntaxNode node,
        IMethodSymbol called,
        CallTargetPlan plan,
        ref TranspileContext context)
    {
        var message = DialectCallSupport.GetNotImplementedMessage(plan.Method, plan.Dialect);
        var writer = context.Emitter.Writer;
        var arguments = node is InvocationExpressionSyntax call ? call.ArgumentList.Arguments : default;
        var returnType = called.ReturnType;
        var isVoid = returnType.SpecialType == SpecialType.System_Void;
        if (isVoid && arguments.Count == 0)
        {
            writer.Append($"{GSharpInternalNames.Prelude.Unsupported}(\"{message}\")");
            return;
        }

        using (writer.Parentheses())
        {
            var sequence = default(EvaluationOrder.CallSequence);
            for (var i = 0; i < arguments.Count; i++)
            {
                writer.Append("static_cast<void>");
                using (writer.Parentheses())
                {
                    sequence.AppendArgument(arguments[i], called.FindParameter(arguments, i), ref context);
                }

                writer.Append(",");
            }

            writer.Append($"{GSharpInternalNames.Prelude.Unsupported}(\"{message}\")");
            if (!isVoid)
            {
                writer.Append(",");
                DefaultValue.AppendZero(returnType, ref context);
            }
        }
    }

    private static SyntaxToken GetOperatorToken(ExpressionSyntax node) => node switch
    {
        BinaryExpressionSyntax binary => binary.OperatorToken,
        AssignmentExpressionSyntax assignment => assignment.OperatorToken,
        PrefixUnaryExpressionSyntax prefix => prefix.OperatorToken,
        PostfixUnaryExpressionSyntax postfix => postfix.OperatorToken,
        _ => throw new ArgumentException($"{node.Kind()} is not an operator expression.", nameof(node))
    };
}
