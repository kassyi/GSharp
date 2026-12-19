using Kassyi.Curius.Compiler.Models;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Roslyn analyzer that enforces GPU kernel barrier synchronization and state machine constraints (CURI0037 - CURI0047,
/// CURI0061, CURI0062, CURI0083, CURI0084), and the thread divergence of dynamic shared memory placement (CURI0077).
/// Optimized for minimal AST passes, zero-allocation traversal, and fast-path exits.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class BarrierUsageAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            CuriusDiagnostics.UnsupportedSyntax, // CURI0003 (a barrier in the scope of a using)
            CuriusDiagnostics.DivergentBarrierProhibited, // CURI0037
            CuriusDiagnostics.ExceptionHandlingInKernelProhibited, // CURI0038
            CuriusDiagnostics.CrossBarrierRefStructProhibited, // CURI0039
            CuriusDiagnostics.CrossBarrierGotoProhibited, // CURI0040
            CuriusDiagnostics.CrossBarrierLocalPointerProhibited, // CURI0041
            CuriusDiagnostics.ExternalBarrierCallProhibited, // CURI0042
            CuriusDiagnostics.FixedBlockBarrierProhibited, // CURI0043
            CuriusDiagnostics.RecursiveBarrierProhibited, // CURI0045
            CuriusDiagnostics.AsyncYieldInKernelProhibited, // CURI0046
            CuriusDiagnostics.LockStatementInKernelProhibited, // CURI0047
            CuriusDiagnostics.RecursiveDeviceFunctionBarrierProhibited, // CURI0061
            CuriusDiagnostics.SuspendingCallInUnsupportedContext, // CURI0062
            CuriusDiagnostics.IteratorShapeNotSupported, // CURI0070
            CuriusDiagnostics.IteratorBodyConstructNotSupported, // CURI0072
            CuriusDiagnostics.DivergentDynamicSharedMemory, // CURI0077
            CuriusDiagnostics.LaunchDependentDivergentBarrier, // CURI0083
            CuriusDiagnostics.BarrierAfterDivergentExit, // CURI0084
            CuriusDiagnostics.GotoEntersReconvergenceRegionMiddle // CURI0120
        );

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        // Pinpoint hook for Gpu.SyncThreads() calls: O(1) detection for external methods (CURI0042)
        // Eliminates the need to traverse full ASTs of thousands of regular non-GPU methods.
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);

        // CURI0062: a variable that a call or a property selects by reference, assigned a value that holds a split
        context.RegisterSyntaxNodeAction(AnalyzeAssignment,
            SyntaxKind.SimpleAssignmentExpression, SyntaxKind.AddAssignmentExpression,
            SyntaxKind.SubtractAssignmentExpression, SyntaxKind.MultiplyAssignmentExpression,
            SyntaxKind.DivideAssignmentExpression, SyntaxKind.ModuloAssignmentExpression,
            SyntaxKind.AndAssignmentExpression, SyntaxKind.OrAssignmentExpression,
            SyntaxKind.ExclusiveOrAssignmentExpression, SyntaxKind.LeftShiftAssignmentExpression,
            SyntaxKind.RightShiftAssignmentExpression, SyntaxKind.UnsignedRightShiftAssignmentExpression,
            SyntaxKind.CoalesceAssignmentExpression);

        // Comprehensive state machine rules: only invoked for [GpuKernel] entrypoints.
        context.RegisterSyntaxNodeAction(AnalyzeKernelMethod, SyntaxKind.MethodDeclaration);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (!IsSyncThreadsInvocation(invocation, context.SemanticModel))
        {
            AnalyzeSuspendingCallContext(context, invocation);
            AnalyzeHeldRefStructValue(context, invocation);
            return;
        }

        // Find enclosing method symbol
        var enclosingSymbol = context.ContainingSymbol;
        while (enclosingSymbol != null && enclosingSymbol.Kind != SymbolKind.Method)
        {
            enclosingSymbol = enclosingSymbol.ContainingSymbol;
        }

        if (enclosingSymbol is not IMethodSymbol enclosingMethod)
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.ExternalBarrierCallProhibited,
                invocation.GetLocation());
            return;
        }

        if (!GpuExecutionSpace.IsGpuFunction(enclosingMethod))
        {
            context.ReportDiagnostic(
                CuriusDiagnostics.ExternalBarrierCallProhibited,
                invocation.GetLocation());
        }
    }

    private static void AnalyzeAssignment(SyntaxNodeAnalysisContext context)
    {
        if (!IsInGpuMethod(context.ContainingSymbol))
        {
            return;
        }

        var models = CpuBarrierModels.Read(context.Options.AnalyzerConfigOptionsProvider.GlobalOptions);
        var assignment = (AssignmentExpressionSyntax)context.Node;
        if (StateMachineOnlyFormFinder.FindRefReturnTargetValue(
                assignment, context.SemanticModel, models.BuildsCpuPaths) is { } finding &&
            !IsStackOnlyKernel(context, models))
        {
            ReportFrameUnholdable(context, finding);
        }
    }

    // CURI0062: a ref struct value that the expression evaluates before this split (a span that a call returns)
    private static void AnalyzeHeldRefStructValue(SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation)
    {
        if (!IsInGpuMethod(context.ContainingSymbol))
        {
            return;
        }

        var models = CpuBarrierModels.Read(context.Options.AnalyzerConfigOptionsProvider.GlobalOptions);
        if (StateMachineOnlyFormFinder.FindAfterRefStructValue(invocation, context.SemanticModel,
                models.BuildsCpuPaths) is { } finding &&
            !IsStackOnlyKernel(context, models))
        {
            ReportFrameUnholdable(context, finding);
        }
    }

    // [WHY] A kernel that both CPU paths run on stacks keeps the reference or the span in a local of the thread's stack
    // and is translated in place as on CUDA; it never falls back to the state machine, whose frame cannot carry them
    // (#2105). A device function stays reported: one that is eligible itself still runs as a state machine when a kernel
    // that falls back calls it, which only the generator sees (HeldRefLocalReports). Asked only once a report is found,
    // as the eligibility walks the body
    private static bool IsStackOnlyKernel(SyntaxNodeAnalysisContext context, CpuBarrierModels models) =>
        CpuModelConfiguration.MayRunOnStacksOnEveryPath(models) &&
        context.Node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { } declaration &&
        context.SemanticModel.GetDeclaredSymbol<IMethodSymbol>(declaration) is { } method &&
        method.HasAttribute(KnownAttributes.GpuKernel) &&
        CpuModelChoice.RunsOnStacksOnEveryPath(method, declaration, context.SemanticModel, models) &&
        KeepsOrderOnStacks(context.Node, method, declaration, context.SemanticModel);

    // [WHY] A kernel that reaches Warp.ActiveMask() is not written as it is on stacks: its body runs the structured
    // passes of the state machine (AstLoweringPipeline.LowerForStack). The split pass of the IR keeps a reference or a
    // span in a local there, but a statement it leaves to the syntax passes (a ref conditional target, a statement in an
    // opaque node) gets its split hoisted, and what C# evaluates before the split runs after it, as on the state machine.
    // The pass records an expression body by the span of its arrow clause, the source of the statement it becomes
    private static bool KeepsOrderOnStacks(SyntaxNode node, IMethodSymbol kernel, MethodDeclarationSyntax declaration,
        SemanticModel model) =>
        !SuspensionAnalysis.ReachesActiveMaskOnStack(kernel, model.Compilation) ||
        (node.FirstAncestorOrSelf<SyntaxNode>(static n => n is StatementSyntax or ArrowExpressionClauseSyntax) is
             { } statement &&
         StackBodies.Get(declaration, model, kernel.OriginalDefinition, isDeviceFunction: false).Body is { } body &&
         body.IrLoweredStatements.Contains(statement.Span));

    private static void ReportFrameUnholdable(SyntaxNodeAnalysisContext context, StateMachineOnlyFinding finding) =>
        context.ReportDiagnostic(CuriusDiagnostics.SuspendingCallInUnsupportedContext, finding.Location,
            finding.Name, StateMachineOnlyForms.ContextOf(finding.Form), finding.Detail);

    private static void AnalyzeKernelMethod(SyntaxNodeAnalysisContext context)
    {
        var methodDecl = (MethodDeclarationSyntax)context.Node;
        var semanticModel = context.SemanticModel;
        var methodSymbol = semanticModel.GetDeclaredSymbol<IMethodSymbol>(methodDecl);
        if (methodSymbol == null)
        {
            return;
        }

        // The control flow graph and the uniformity analysis, built once for the validators that need them
        var flow = new MethodFlowGraph(semanticModel, methodDecl);
        if (methodSymbol.HasAttribute(KnownAttributes.GpuDeviceFunction))
        {
            // CURI0077: in every device function, as a device function without a barrier may declare one
            DynamicSharedMemoryDivergenceValidator.Analyze(context, methodDecl, semanticModel, flow);

            // CURI0061: the frame of a recursive barrier-reaching device function would contain itself
            if (SuspensionAnalysis.IsRecursiveSuspendingFunction(methodSymbol, semanticModel.Compilation))
            {
                context.ReportDiagnostic(
                    CuriusDiagnostics.RecursiveDeviceFunctionBarrierProhibited,
                    methodDecl.Identifier.GetLocation(),
                    methodSymbol.Name);
            }

            // A device function that reaches a barrier or is an iterator is validated for state machine / iterator
            // rules
            if (SuspensionAnalysis.IsSuspendingFunction(methodSymbol, semanticModel.Compilation) ||
                IteratorTypeResolver.ContainsAnyYield(methodDecl.Body))
            {
                new KernelBarrierValidator(context, methodDecl, semanticModel, isKernel: false, flow).Analyze();
            }

            return;
        }

        if (!methodSymbol.HasAttribute(KnownAttributes.GpuKernel))
        {
            return;
        }

        new KernelBarrierValidator(context, methodDecl, semanticModel, isKernel: true, flow).Analyze();
        DynamicSharedMemoryDivergenceValidator.Analyze(context, methodDecl, semanticModel, flow);
    }

    // CURI0062: the state machine splits only the statements of a kernel or device function body, and the operands that
    // ConditionalEvaluationRewriter turns into statements. A call that suspends anywhere else cannot be resumed, and a
    // warp shuffle anywhere else is not a split point, so a lane would read another lane's value before that lane wrote
    // it, or the shuffle would run where C# does not evaluate it (#1274). A struct member body is not turned into a
    // state machine either; the transpiler reports a suspending call or a warp shuffle there when it writes the body
    // (StructMemberSuspendingCall), so that a member that device code never runs is not reported.
    private static void AnalyzeSuspendingCallContext(SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation)
    {
        var (unsupportedContext, shuffleContext) = FindUnsupportedContexts(invocation, context.SemanticModel);
        var byReferenceArgument = FindNonVariableByReferenceArgument(invocation, context.SemanticModel);
        if (unsupportedContext == null && shuffleContext == null && byReferenceArgument == null)
        {
            return;
        }

        // A call that C# removes, or one in its arguments, never runs (RemovedCalls)
        if (context.SemanticModel.GetSymbol(invocation) is not IMethodSymbol callee ||
            !IsInGpuMethod(context.ContainingSymbol) ||
            RemovedCalls.IsInRemovedCall(invocation, context.SemanticModel))
        {
            return;
        }

        if (TryReportWarpShuffleContext(context, invocation, callee, shuffleContext) ||
            !SuspensionAnalysis.IsSuspendingFunction(callee, context.SemanticModel.Compilation))
        {
            return;
        }

        if (unsupportedContext != null)
        {
            context.ReportDiagnostic(CuriusDiagnostics.SuspendingCallInUnsupportedContext, invocation.GetLocation(),
                callee.Name, unsupportedContext, SplitPointPlacement.SuspendingDeviceFunctionCallee);
        }

        if (byReferenceArgument != null)
        {
            // [WHY] The callee is called again on every resume, which would compute the reference again
            context.ReportDiagnostic(CuriusDiagnostics.SuspendingCallInUnsupportedContext,
                byReferenceArgument.GetLocation(),
                callee.Name, StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallWithByReferenceArgument),
                SplitPointPlacement.SuspendingDeviceFunctionCallee);
        }
    }

    // The CURI0062 context of the call where a call that suspends, and where a warp shuffle, cannot stand; null where it
    // may. A split that the CPU paths would hoist out of a creation with a collection initializer, before what C#
    // evaluates first, is such a place for both until #2105
    internal static (string? Suspending, string? Shuffle) FindUnsupportedContexts(InvocationExpressionSyntax invocation,
        SemanticModel model)
    {
        var initializerContext = CollectionInitializerSplitContext.IsReordered(invocation, model)
            ? CollectionInitializerSplitContext.Context
            : null;
        var reselectedReceiverContext = FindReselectedReceiverCallContext(invocation, model);
        return (
            SplitPointPlacement.FindUnsupportedContext(invocation, model, isWarpShuffle: false)
                ?? initializerContext
                ?? reselectedReceiverContext,
            SplitPointPlacement.FindUnsupportedContext(invocation, model, isWarpShuffle: true)
                ?? initializerContext
                ?? reselectedReceiverContext);
    }

    // A struct instance [GpuDeviceFunction] call whose receiver is passed by reference and selected by a call, a
    // property, a ref conditional, or an unrebuildable Span<T>[i] cannot spill its receiver before a split argument
    private static string? FindReselectedReceiverCallContext(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        SyntaxNode child = invocation;
        for (var ancestor = invocation.Parent;
             ancestor is not (null or StatementSyntax or MemberDeclarationSyntax or AnonymousFunctionExpressionSyntax
                 or LocalFunctionStatementSyntax or SwitchExpressionArmSyntax);
             child = ancestor, ancestor = ancestor.Parent)
        {
            if (ancestor is not ArgumentSyntax
                {
                    Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax outer } argumentList
                } argument ||
                child != argument.Expression ||
                argumentList != outer.ArgumentList)
            {
                continue;
            }

            if (outer.Expression.UnwrapParentheses() is not MemberAccessExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SimpleMemberAccessExpression
                } access)
            {
                continue;
            }

            if (model.GetSafeOperation(outer) is not IInvocationOperation outerOp ||
                !SpilledArguments.IsStructInstanceDeviceFunctionCall(outerOp))
            {
                continue;
            }

            if (!SpilledArguments.IsCopiedOrValueReceiver(outerOp) &&
                SpilledArguments.IsReselectedLocation(access.Expression, model))
            {
                return StateMachineOnlyForms.ContextOf(StateMachineOnlyForm.SuspendingCallInReselectedReceiverArgument);
            }
        }

        return null;
    }

    // [WHY] A shuffle takes its arguments by value, so only where it stands matters. CUDA runs the shuffle where it
    // stands, so a project built only for CUDA, which has no CPU path, accepts it there.
    private static bool TryReportWarpShuffleContext(SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation, IMethodSymbol callee, string? shuffleContext)
    {
        var intrinsic = SyncIntrinsicClassifier.Classify(callee);
        if (intrinsic.Kind != SyncIntrinsicKind.WarpShuffle)
        {
            return false;
        }

        if (shuffleContext != null &&
            CpuBarrierModels.Read(context.Options.AnalyzerConfigOptionsProvider.GlobalOptions).BuildsCpuPaths)
        {
            context.ReportDiagnostic(CuriusDiagnostics.SuspendingCallInUnsupportedContext,
                invocation.GetLocation(), callee.Name, shuffleContext,
                SplitPointPlacement.GetWarpCallee(intrinsic.Shuffle));
        }

        return true;
    }

    // [WHY] A suspending call is called again on every resume, and the lowering keeps a by-reference argument as the
    // location it names, evaluating only its array or pointer and its indices once. A reference that a call, a property
    // or a ref conditional selects would be selected again on every resume, so it is reported; the lowering and this
    // rule read the same classification (SpilledArguments.ClassifyByReference). An argument of an in parameter without
    // the keyword is passed by reference too when C# passes the variable itself (#788 review, #1585). #927 is to keep
    // the reference itself instead.
    internal static ArgumentSyntax? FindNonVariableByReferenceArgument(InvocationExpressionSyntax invocation,
        SemanticModel semanticModel) =>
        invocation.ArgumentList.Arguments
            .AsStackEnumerable()
            .FirstOrDefault(semanticModel, static (argument, model) =>
                SpilledArguments.ClassifyByReference(argument, model) == ByReferencePassing.ReselectedLocation
            );

    private static bool IsInGpuMethod(ISymbol? symbol) =>
        symbol.GetDeclaringMember() is IMethodSymbol declaring && GpuExecutionSpace.IsGpuFunction(declaring);

    /// <summary>
    /// Whether <paramref name="invocation"/> calls <c>Gpu.SyncThreads()</c>, however it is spelled (<c>Gpu.</c>, a
    /// <c>using</c> alias, <c>using static</c>, the full name), by its symbol (<see cref="SyncIntrinsicClassifier"/>).
    /// </summary>
    internal static bool IsSyncThreadsInvocation(InvocationExpressionSyntax invocation, SemanticModel semanticModel)
    {
        // Fast path: a call whose name is not SyncThreads is not resolved
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => null
        };

        return name == TypeConstants.SyncThreadsMethod &&
               semanticModel.GetSymbol(invocation) is IMethodSymbol symbol &&
               SyncIntrinsicClassifier.Classify(symbol).Kind == SyncIntrinsicKind.BlockBarrier;
    }
}
