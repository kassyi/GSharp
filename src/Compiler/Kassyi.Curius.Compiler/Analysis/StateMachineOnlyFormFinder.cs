using Kassyi.Curius.Compiler.Models;

#pragma warning disable SA1402 // The finding and the context are the vocabulary of the finder beside them

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// One form that the CPU state machine cannot keep and that a stack form keeps (a row of
/// <see cref="StateMachineOnlyForms"/> whose <see cref="StateMachineOnlyFormInfo.LiftedOnStacks"/> is true), found in a
/// method: where it is, and what the report of its diagnostic reads.
/// </summary>
/// <param name="Form">The form.</param>
/// <param name="Location">
/// Where the diagnostic of the form is reported. For a form found after the lowering, the place in the user's source of
/// <paramref name="Node"/> (<see cref="SemanticModelExtensions.GetReportLocation"/>): the identifier of a held
/// ref local.
/// </param>
/// <param name="Name">
/// What the message names: the variable (<see cref="StateMachineOnlyForm.HeldRefStruct"/>,
/// <see cref="StateMachineOnlyForm.CapturedVariableOutlivesScope"/>), the function of another assembly
/// (<see cref="StateMachineOnlyForm.StackOnlyImport"/>) or the callee that splits (the two CURI0062 forms). Empty for
/// the forms whose message names nothing.
/// </param>
/// <param name="Detail">
/// The assembly that declares the function (<see cref="StateMachineOnlyForm.StackOnlyImport"/>) or the placement text
/// of the split (the two CURI0062 forms); empty for the others.
/// </param>
/// <param name="Node">
/// For a form found after the lowering, the node of the lowered body that the finding stands for: the declarator of a
/// held ref local or span local, the creation of an array in the frame; <see langword="null"/> for a form of the
/// source.
/// </param>
internal readonly record struct StateMachineOnlyFinding(
    StateMachineOnlyForm Form,
    Location Location,
    string Name = "",
    string Detail = "",
    SyntaxNode? Node = null);

/// <summary>
/// What the stage of the source needs of the project to find the forms of one method: what
/// <see cref="StateMachineOnlyFormFinder.FindInSource"/> reads besides the method.
/// </summary>
/// <param name="BuildsCpuPaths">
/// Whether the project builds the CPU paths (<see cref="CpuBarrierModels.BuildsCpuPaths"/>): a warp shuffle splits the
/// state machine only then, so a split in a CURI0062 form is one only then.
/// </param>
/// <param name="IsCuda">Whether the dialect is CUDA (<see cref="ValidationContext.Dialect"/>).</param>
/// <param name="NeedsManagedStateMachines">
/// Whether the method has a managed form that runs state machines
/// (<see cref="ValidationContext.NeedsManagedStateMachines"/>): the use of a function that has only a stack form is a
/// form only then.
/// </param>
internal readonly record struct StateMachineOnlySourceContext(
    bool BuildsCpuPaths,
    bool IsCuda,
    bool NeedsManagedStateMachines);

/// <summary>
/// Finds the forms that only the CPU state machine cannot keep and that a stack form keeps, in one method, as data: the
/// eight rows of <see cref="StateMachineOnlyForms"/> whose <see cref="StateMachineOnlyFormInfo.LiftedOnStacks"/> is
/// true. The report of each form reads what is found here; whether it is reported (the model of the method,
/// <see cref="CpuModelChoice"/>) is decided where it was.
/// </summary>
/// <remarks>
/// <para>
/// Two stages, because the lowering decides which locals move into the frame and the analyzer cannot run it:
/// <see cref="FindInSource"/> finds the forms that the source shows, <see cref="FindAfterLowering"/> those that the
/// lowered state machine shows. The other 26 rows of the table are reported on every model, so no model choice
/// depends on them; they are not found here.
/// </para>
/// <para>
/// The form is found whatever the configuration, except where the form is the configuration's:
/// <see cref="StateMachineOnlyForm.StackOnlyImport"/> exists only for a caller that runs a managed state machine
/// (<see cref="StateMachineOnlySourceContext.NeedsManagedStateMachines"/>), and a warp shuffle is a split only where
/// the CPU paths are built.
/// </para>
/// <para>
/// When the analysis cannot decide, each form answers as its report did before it was found here, and those answers
/// differ: a body that does not bind has no liveness, and <see cref="StateMachineOnlyForm.HeldRefStruct"/> and
/// <see cref="StateMachineOnlyForm.HeldStackPointer"/> are then not found (only the <c>foreach (ref ...)</c> loops that
/// need no liveness are), while <see cref="StateMachineOnlyForm.CapturedVariableOutlivesScope"/> counts every copy as
/// in the frame. The two CURI0062 forms need an operation tree and are not found without one. Closing the first
/// two is a change of what is reported, not of where it is found.
/// </para>
/// </remarks>
internal static class StateMachineOnlyFormFinder
{
    /// <summary>The forms <see cref="FindInSource"/> can return.</summary>
    public static ImmutableArray<StateMachineOnlyForm> SourceForms { get; } =
    [
        StateMachineOnlyForm.HeldRefStruct,
        StateMachineOnlyForm.HeldStackPointer,
        StateMachineOnlyForm.CapturedVariableOutlivesScope,
        StateMachineOnlyForm.StackOnlyImport,
        StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue,
        StateMachineOnlyForm.SuspendingCallAfterRefStructValue
    ];

    /// <summary>The forms <see cref="FindAfterLowering"/> can return.</summary>
    public static ImmutableArray<StateMachineOnlyForm> LoweringForms { get; } =
    [
        StateMachineOnlyForm.HeldRefStruct,
        StateMachineOnlyForm.HeldRefLocal,
        StateMachineOnlyForm.StackArrayAcrossBarrier
    ];

    /// <summary>
    /// The forms of <see cref="SourceForms"/> in <paramref name="declaration"/>, a kernel or a device function: the
    /// held ref structs and stack pointers first, then the captured copies, the stack-only imports, and the two
    /// suspending call forms, each group in source order.
    /// </summary>
    public static ImmutableArray<StateMachineOnlyFinding> FindInSource(
        MethodDeclarationSyntax declaration,
        SemanticModel model,
        in StateMachineOnlySourceContext context)
    {
        var found = ImmutableArray.CreateBuilder<StateMachineOnlyFinding>();
        found.AddRange(FindHeldLocals(declaration, model));
        if (declaration.GetBodyNode() is { } body)
        {
            var plans = LambdaCaptureEscapes.Analyze(body, model.Compilation);
            found.AddRange(FindCapturedCopies(declaration, plans, model));
        }

        foreach (var use in ImportedDeviceCodeRule.FindStackOnlyUses(
                     declaration, model, context.IsCuda, context.NeedsManagedStateMachines))
        {
            found.Add(StackOnlyImportOf(use));
        }

        foreach (var node in declaration.DescendantNodes())
        {
            switch (node)
            {
                case AssignmentExpressionSyntax assignment when
                    FindRefReturnTargetValue(assignment, model, context.BuildsCpuPaths) is { } target:
                    found.Add(target);
                    break;
                case InvocationExpressionSyntax invocation when
                    !BarrierUsageAnalyzer.IsSyncThreadsInvocation(invocation, model) &&
                    FindAfterRefStructValue(invocation, model, context.BuildsCpuPaths) is { } afterValue:
                    found.Add(afterValue);
                    break;
            }
        }

        return found.ToImmutable();
    }

    /// <summary>
    /// The ref and ref struct variables, ref parameters and <c>foreach (ref ...)</c> variables
    /// (<see cref="StateMachineOnlyForm.HeldRefStruct"/>, CURI0039) and the pointers to a local or a <c>stackalloc</c>
    /// block (<see cref="StateMachineOnlyForm.HeldStackPointer"/>, CURI0041) that are live across a split of
    /// <paramref name="declaration"/>.
    /// </summary>
    /// <remarks>Without liveness (the body does not bind), only the <c>foreach (ref ...)</c> loops are found.</remarks>
    public static ImmutableArray<StateMachineOnlyFinding> FindHeldLocals(
        MethodDeclarationSyntax declaration,
        SemanticModel model) =>
        OfHeldLocals(CrossBarrierLocals.Find(declaration, model));

    /// <summary>
    /// The held variables and pointers among <paramref name="locals"/>, which <see cref="CrossBarrierLocals"/> found:
    /// the same findings as <see cref="FindHeldLocals"/>, for a report that has the scan of its method already. A local
    /// of an iterator (CURI0072) is not one of these forms and is left out.
    /// </summary>
    internal static ImmutableArray<StateMachineOnlyFinding> OfHeldLocals(ImmutableArray<CrossBarrierLocal> locals)
    {
        var found = ImmutableArray.CreateBuilder<StateMachineOnlyFinding>();
        foreach (var local in locals)
        {
            if (local.Descriptor.Id == CuriusDiagnostics.CrossBarrierRefStructProhibited.Id)
            {
                found.Add(new StateMachineOnlyFinding(StateMachineOnlyForm.HeldRefStruct, local.Location, local.Name));
            }
            else if (local.Descriptor.Id == CuriusDiagnostics.CrossBarrierLocalPointerProhibited.Id)
            {
                found.Add(new StateMachineOnlyFinding(StateMachineOnlyForm.HeldStackPointer, local.Location,
                    local.Name));
            }
        }

        return found.ToImmutable();
    }

    /// <summary>
    /// The captured variables of <paramref name="method"/> that C++ copies into a closure and that the state machine
    /// keeps in its frame (<see cref="StateMachineOnlyForm.CapturedVariableOutlivesScope"/>, CURI0127): a copy whose
    /// variable, or whose local that keeps the delegate, is live across a split. A copy is found once per capturing
    /// node and variable.
    /// </summary>
    /// <param name="method">The method; the plans are those of its body.</param>
    /// <param name="plans">
    /// What <see cref="LambdaCaptureEscapes.Analyze"/> says of the body of <paramref name="method"/>.
    /// </param>
    /// <param name="model">The semantic model of the method.</param>
    /// <remarks>Without liveness (the body does not bind), every copy counts as in the frame.</remarks>
    public static ImmutableArray<StateMachineOnlyFinding> FindCapturedCopies(
        MethodDeclarationSyntax method,
        LambdaCapturePlanSet plans,
        SemanticModel model)
    {
        if (plans.Copies.IsEmpty)
        {
            return ImmutableArray<StateMachineOnlyFinding>.Empty;
        }

        var tracked = ImmutableArray.CreateBuilder<ISymbol>();
        foreach (var copy in plans.Copies)
        {
            tracked.Add(copy.Variable);
            if (copy.Holder != null)
            {
                tracked.Add(copy.Holder);
            }
        }

        var live = new MethodFlowGraph(model, method).TryGetLiveness(out var graph, out var liveness)
            ? CrossBarrierLiveness.FindLiveAcrossSplit(graph, liveness, tracked)
            : null;
        var found = ImmutableArray.CreateBuilder<StateMachineOnlyFinding>();
        var seen = new HashSet<(SyntaxNode, ISymbol)>();
        var next = 0;
        foreach (var copy in plans.Copies)
        {
            var inFrame = live is null;
            if (live is not null)
            {
                inFrame = live[next++];
                if (copy.Holder != null)
                {
                    inFrame |= live[next++];
                }
            }

            if (inFrame && seen.Add((copy.Node, copy.Variable)))
            {
                found.Add(new StateMachineOnlyFinding(
                    StateMachineOnlyForm.CapturedVariableOutlivesScope, copy.Node.GetLocation(), copy.Variable.Name));
            }
        }

        return found.ToImmutable();
    }

    /// <summary>
    /// The finding of <paramref name="use"/>, a use of a function of another assembly that has only a stack form
    /// (<see cref="StateMachineOnlyForm.StackOnlyImport"/>, CURI0089).
    /// </summary>
    internal static StateMachineOnlyFinding StackOnlyImportOf(ImportedDeviceCodeRule.StackOnlyUse use) =>
        new(StateMachineOnlyForm.StackOnlyImport, use.Location, use.FunctionName, use.AssemblyName);

    /// <summary>
    /// The finding for <paramref name="assignment"/> when its target is a variable that a call, a property or an
    /// indexer selects by reference and its value holds a split
    /// (<see cref="StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue"/>, CURI0062), or <see langword="null"/>.
    /// The location is the target.
    /// </summary>
    internal static StateMachineOnlyFinding? FindRefReturnTargetValue(
        AssignmentExpressionSyntax assignment,
        SemanticModel model,
        bool buildsCpuPaths) =>
        FrameUnholdableSplitContexts.FindRefReturnTargetSplit(assignment, model, buildsCpuPaths) is { } report
            ? OfReport(StateMachineOnlyForm.SuspendingCallInRefReturnTargetValue, report)
            : null;

    /// <summary>
    /// The finding for <paramref name="invocation"/> when it is a split that another operand of its expression follows,
    /// one that evaluated a ref struct value
    /// (<see cref="StateMachineOnlyForm.SuspendingCallAfterRefStructValue"/>, CURI0062), or <see langword="null"/>. The
    /// location is the value.
    /// </summary>
    internal static StateMachineOnlyFinding? FindAfterRefStructValue(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        bool buildsCpuPaths) =>
        FrameUnholdableSplitContexts.FindHeldRefStructValue(invocation, model, buildsCpuPaths) is { } report
            ? OfReport(StateMachineOnlyForm.SuspendingCallAfterRefStructValue, report)
            : null;

    private static StateMachineOnlyFinding OfReport(
        StateMachineOnlyForm form,
        FrameUnholdableSplitContexts.Report report) =>
        new(form, report.Node.GetLocation(), report.CalleeName, report.Placement);

    /// <summary>
    /// The forms of <see cref="LoweringForms"/> in <paramref name="lowered"/>, the state machine of one method: the
    /// held ref locals and spans first (<see cref="FindHeldRefForms"/>), then the arrays in the
    /// frame.
    /// </summary>
    /// <param name="lowered">The method lowered to a state machine.</param>
    /// <param name="model">The semantic model that maps the lowered body to the user's source.</param>
    public static ImmutableArray<StateMachineOnlyFinding> FindAfterLowering(
        LoweredStateMachine lowered,
        SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<StateMachineOnlyFinding>();
        found.AddRange(FindHeldRefForms(lowered, model));
        foreach (var node in lowered.LoweredBody.DescendantNodes())
        {
            if (node is ArrayCreationExpressionSyntax creation &&
                GpuCodeConstraints.IsStackArrayAcrossBarrier(creation, model))
            {
                found.Add(new StateMachineOnlyFinding(
                    StateMachineOnlyForm.StackArrayAcrossBarrier, model.GetReportLocation(creation), Node: creation));
            }
        }

        return found.ToImmutable();
    }

    /// <summary>
    /// The ref locals that <paramref name="lowered"/> keeps in its frame and that the analyzer does not report as
    /// CURI0039 (<see cref="StateMachineOnlyForm.HeldRefLocal"/>, CURI0003: rebound with <c>= ref</c>, used in another
    /// state, or a <c>ref</c> foreach variable that holds no split), then the span locals that a state reads before it
    /// writes them (<see cref="StateMachineOnlyForm.HeldRefStruct"/>, CURI0039 of the generator), in the order of the
    /// frame. The name of a span is its identifier.
    /// </summary>
    internal static ImmutableArray<StateMachineOnlyFinding> FindHeldRefForms(
        LoweredStateMachine lowered,
        SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<StateMachineOnlyFinding>();
        foreach (var held in lowered.HeldRefLocals)
        {
            if (!held.IsReportedLive)
            {
                found.Add(new StateMachineOnlyFinding(
                    StateMachineOnlyForm.HeldRefLocal, HeldRefLocalSite.IdentifierLocation(held.Declarator, model),
                    Node: held.Declarator));
            }
        }

        foreach (var span in lowered.SpansAcrossStates)
        {
            found.Add(new StateMachineOnlyFinding(
                StateMachineOnlyForm.HeldRefStruct, HeldRefLocalSite.IdentifierLocation(span, model),
                span.Identifier.ValueText, Node: span));
        }

        return found.ToImmutable();
    }
}
