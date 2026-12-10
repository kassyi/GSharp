using Kassyi.GSharp.Compiler.Ir.Splitting;

namespace Kassyi.GSharp.Compiler.Lowering;

/// <summary>Connects all AST lowering passes into a pipeline that transforms standard C# kernel bodies into a flat state machine.</summary>
public static class AstLoweringPipeline
{
    // [WHY] Tests turn the split pass of the IR off, in the generator too, to compare what it writes with what the
    // syntax passes alone write
    private static readonly AsyncLocal<bool> s_withoutIrSplitLowering = new();

    /// <summary>Lowers the body of a kernel or device function, block or expression body, into a flat state machine.</summary>
    /// <param name="method">A method that has a body (see <see cref="MethodDeclarationSyntaxExtensions.HasBody"/>).</param>
    /// <param name="semanticModel">A semantic model of the compilation, used to find the calls that split the state machine.</param>
    /// <param name="owner">
    /// The symbol of <paramref name="method"/>. The value parameters it writes live in the frame
    /// (<see cref="LoweredStateMachine.CopiedParameters"/>), because a kernel and a device function are both resumed
    /// with their original arguments.
    /// </param>
    /// <param name="isDeviceFunction">Whether <paramref name="method"/> is a device function rather than a kernel.</param>
    public static LoweredStateMachine Lower(MethodDeclarationSyntax method, SemanticModel? semanticModel,
        IMethodSymbol? owner, bool isDeviceFunction)
    {
        var body = method.GetBodyNode()
                   ?? throw new InvalidOperationException("A method without a body cannot be lowered into a state machine.");
        return Lower(body, ReturnsValue(method), semanticModel, owner, isDeviceFunction);
    }

    /// <summary>
    /// The body of a method that reaches Warp.ActiveMask() for the CPU stack models: the same passes as the state
    /// machine up to the reconvergence regions and its labeled jumps, so that the regions fall where the state machine
    /// puts them, and none of the passes that flatten the body into states.
    /// </summary>
    /// <param name="method">
    /// A method that has a body (see <see cref="MethodDeclarationSyntaxExtensions.HasBody"/>).
    /// </param>
    /// <param name="semanticModel">A semantic model of the compilation.</param>
    /// <param name="owner">The symbol of <paramref name="method"/>.</param>
    /// <param name="isDeviceFunction">
    /// Whether <paramref name="method"/> is a device function rather than a kernel.
    /// </param>
    internal static StackLoweredBody LowerForStack(MethodDeclarationSyntax method, SemanticModel semanticModel,
        IMethodSymbol owner, bool isDeviceFunction)
    {
        var body = method.GetBodyNode()
                   ?? throw new InvalidOperationException("A method without a body cannot be lowered for a stack.");
        var bodyModel = ResolveBodyModel(body, semanticModel) ?? semanticModel;
        var reconvergence = ReconvergenceInserter.TryCreate(bodyModel, owner, isDeviceFunction, stackForm: true);
        var names = new LoweringTempNames();
        var structuredBody = RunStructuredPasses(body, ReturnsValue(method), bodyModel, names,
            CreateIrPass(bodyModel, owner, body, names, IrSpillForm.Stack), reconvergence, new UsingDeclarationScopes());
        // [WHY] PrepareBody detached the labels of the targets that hold a split point (LabeledStatementSplitter), so a
        // labeled break or continue to them finds its target only by the mark; the state machine turns those into plain
        // jumps and gotos right after the regions, and so does the stack body
        var resolvedBody = new LabeledJumpRewriter().Rewrite(structuredBody);
        // [WHY] The stack models write the body as it is, where the state machine moves every local into its frame:
        // the locals that the passes left out of the scope of their uses, untyped or not definitely assigned are
        // declared again (StackBodyLocals). The state machine never runs this step
        var localsBody = StackBodyLocals.Normalize(resolvedBody, bodyModel);
        return new StackLoweredBody(localsBody, reconvergence?.RegionCount ?? 0);
    }

    // The prepared body after the passes that keep the structure of the source (CreateStructuredPasses)
    private static BlockSyntax RunStructuredPasses(CSharpSyntaxNode body, bool returnsValue, SemanticModel bodyModel,
        LoweringTempNames names, IrSplitLoweringPass? irPass, ReconvergenceInserter? reconvergence,
        IBlockLoweringPass? beforeRegions = null)
    {
        var structuredBody = PrepareBody(body, returnsValue, bodyModel);
        var passes = CreateStructuredPasses(new ConditionalEvaluationRewriter(names, bodyModel),
            new WarpInstructionRewriter(bodyModel, names), reconvergence, irPass, beforeRegions);
        foreach (var pass in passes)
        {
            structuredBody = pass.Rewrite(structuredBody);
        }

        return structuredBody;
    }

    private static bool ReturnsValue(MethodDeclarationSyntax method) =>
        method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };

    private static IrSplitLoweringPass? CreateIrPass(SemanticModel? bodyModel, IMethodSymbol? owner,
        CSharpSyntaxNode body, LoweringTempNames names, IrSpillForm form) =>
        !s_withoutIrSplitLowering.Value && bodyModel != null && owner != null
            ? new IrSplitLoweringPass(bodyModel, owner, body, names, form)
            : null;

    /// <summary>Lowers a kernel block into a flat state machine block and extracts hoisted context fields.</summary>
    /// <param name="body">The kernel or device function body.</param>
    /// <param name="semanticModel">
    /// A semantic model of the compilation, used to find the calls that split the state machine (barriers, warp shuffles,
    /// calls that suspend). Without it, only the calls that already carry a split annotation split the state machine.
    /// </param>
    /// <param name="owner">
    /// The kernel or device function that declares <paramref name="body"/>, whose written value parameters live in the
    /// frame, or <see langword="null"/> when there is none (a body built by a test), which copies no parameter.
    /// </param>
    /// <param name="isDeviceFunction">Whether <paramref name="body"/> is the body of a device function rather than a kernel.</param>
    public static LoweredStateMachine Lower(BlockSyntax body, SemanticModel? semanticModel, IMethodSymbol? owner,
        bool isDeviceFunction) =>
        Lower(body, returnsValue: false, semanticModel, owner, isDeviceFunction);

    // owner is the method that declares body: the device function, or the kernel when its symbol is known
    private static LoweredStateMachine Lower(CSharpSyntaxNode body, bool returnsValue, SemanticModel? semanticModel,
        IMethodSymbol? owner, bool isDeviceFunction)
    {
        var bodyModel = ResolveBodyModel(body, semanticModel);
        var annotatedBody = PrepareBody(body, returnsValue, bodyModel);

        // [WHY] A kernel or a suspending device function is resumed with its original arguments on every state entry, so
        // every non-ref-struct by-value parameter of a split function lives in its frame (#879, #944, #992, #1000).
        var copiedParameters = owner != null
            ? FindCopiedValueParameters(owner)
            : ImmutableArray<string>.Empty;

        var reconvergence = ReconvergenceInserter.TryCreate(bodyModel, owner, isDeviceFunction);
        var names = new LoweringTempNames();
        var irPass = CreateIrPass(bodyModel, owner, body, names, IrSpillForm.Frame);
        var hoistedBody = annotatedBody;
        foreach (var pass in CreatePasses(bodyModel, reconvergence, names, irPass))
        {
            hoistedBody = pass.Rewrite(hoistedBody);
        }

        // [WHY] Found once, before ContextHoister rewrites declarations, and given to both passes so that they agree
        var statePlan = StateLabelPlanner.Plan(hoistedBody, bodyModel);
        var refLocals = RefLocalLiveness.Analyze(body, bodyModel);
        // [WHY] One decision of which local functions move in front of the switch, for the hoister (the locals they
        // capture) and the lowerer (the functions); a body without a split point moves nothing
        var movedFunctions = StateMachineLocalFunctions.Plan(hoistedBody, bodyModel);
        var hoister = new ContextHoister(copiedParameters, bodyModel, owner, statePlan, refLocals?.StaysLocal)
        {
            CapturedByMovedFunctions = movedFunctions.Captured
        };
        var (contextHoistedBody, contextFields) = hoister.Hoist(hoistedBody);
        if (!hoister.HasSplitPoint)
        {
            // [WHY] A body without a split point runs once and reads its parameters where they are
            copiedParameters = ImmutableArray<string>.Empty;
        }

        var lowerer = new StateMachineLowerer(isDeviceFunction, bodyModel, statePlan)
        {
            MovedLocalFunctions = hoister.HasSplitPoint ? movedFunctions.Functions : [],
            LiftedConstants = hoister.LiftedConstants
        };
        lowerer.ReserveWarpSites(reconvergence?.RegionCount ?? 0);
        var stateMachineBody = lowerer.Lower(contextHoistedBody);
        if (hoister.HasSplitPoint)
        {
            stateMachineBody = stateMachineBody.WithAdditionalAnnotations(LoweringAnnotations.SplitStateMachineAnnotation);
        }

        var lowered = new LoweredStateMachine(stateMachineBody, contextFields, lowerer.CallSites, copiedParameters,
            WarpSiteCount: lowerer.WarpSiteCount)
        {
            HeldRefLocals = FindHeldRefLocals(contextFields, bodyModel, refLocals)
        };
        return lowered with
        {
            SpansAcrossStates = SpanAcrossStates.Find(lowered, bodyModel, body.Parent as MethodDeclarationSyntax),
            GotosToChainedLabelsAcrossStates = statePlan.GotosToChainedLabelsAcrossStates
        };
    }

    // [WHY] A loop header is evaluated at its own place in every iteration. The first round leaves headers alone; once
    // LoopRewriter has turned them into statements of the flat list, the second round lowers them there. Each pass
    // keeps one instance across both rounds so that temporaries and labels stay unique, and the passes that declare
    // temporaries share their names. A method that reaches Warp.ActiveMask() makes its lanes wait for each other where
    // a thread-dependent branch or loop ends (#844, reconvergence), on the structure of the source, before the branches
    // and loops are flattened. The split pass of the IR writes out the statements it plans first; the syntax passes
    // leave those alone and hoist the split points of the rest.
    private static ImmutableArray<IBlockLoweringPass> CreatePasses(SemanticModel? bodyModel,
        ReconvergenceInserter? reconvergence, LoweringTempNames names, IrSplitLoweringPass? irPass)
    {
        var conditionalRewriter = new ConditionalEvaluationRewriter(names, bodyModel);
        var warpRewriter = new WarpInstructionRewriter(bodyModel, names);
        var branchRewriter = new BranchRewriter(bodyModel);
        var passes = ImmutableArray.CreateBuilder<IBlockLoweringPass>(12);
        passes.AddRange(CreateStructuredPasses(conditionalRewriter, warpRewriter, reconvergence, irPass));

        // [WHY] After the reconvergence regions, which follow the structure of the source (a break to a loop leaves
        // the regions up to its end, and the lanes meet where the break label is, after the loop), and before the
        // passes that leave a labeled jump as it is (#1990). LowerForStack runs it at the same place
        passes.Add(new LabeledJumpRewriter());
        passes.AddRange(branchRewriter, new ForEachRewriter(bodyModel), new LoopRewriter(), conditionalRewriter,
            warpRewriter, branchRewriter);
        return passes.ToImmutable();
    }

    // The passes that keep the structure of the source: the split pass of the IR, the first round of the two passes
    // that turn the operands of &&, || and ?: and the warp collectives into statements, and the reconvergence regions,
    // which are placed on what those passes leave. The state machine (CreatePasses) and the stack models
    // (LowerForStack) both start with them, so the regions fall in the same places.
    private static ImmutableArray<IBlockLoweringPass> CreateStructuredPasses(
        ConditionalEvaluationRewriter conditionalRewriter, WarpInstructionRewriter warpRewriter,
        ReconvergenceInserter? reconvergence, IrSplitLoweringPass? irPass,
        IBlockLoweringPass? beforeRegions = null)
    {
        var passes = ImmutableArray.CreateBuilder<IBlockLoweringPass>(5);
        if (irPass != null)
        {
            passes.Add(irPass);
        }

        passes.Add(conditionalRewriter);
        passes.Add(warpRewriter);
        if (beforeRegions != null)
        {
            passes.Add(beforeRegions);
        }

        if (reconvergence != null)
        {
            passes.Add(reconvergence);
        }

        return passes.ToImmutable();
    }

    // The hoisted ref locals, each with whether GSH0039 reports it (RefLocalLiveness.ReportedLive)
    private static ImmutableArray<HeldRefLocal> FindHeldRefLocals(IReadOnlyList<VariableDeclaratorSyntax> contextFields,
        SemanticModel? bodyModel, RefLocalLiveness? refLocals)
    {
        var held = ImmutableArray.CreateBuilder<HeldRefLocal>();
        foreach (var field in contextFields)
        {
            if (field.Parent is not VariableDeclarationSyntax declaration ||
                !RefLocalLiveness.IsRefType(declaration.Type))
            {
                continue;
            }

            var symbol = LoweringIdentity.ForDeclaration(field, bodyModel).Symbol;
            var isReportedLive = symbol != null && refLocals != null && refLocals.ReportedLive.Contains(symbol);

            // The variable of a foreach (ref ...) whose loop has a split point is the one that the analyzer reports as
            // GSH0039 (RefForEachSplit, the same rule); any other held variable stays GSH0003 (#1657)
            var isForEachVariable = bodyModel != null &&
                                    symbol is { DeclaringSyntaxReferences: [var reference] } &&
                                    reference.GetSyntax() is ForEachStatementSyntax loop &&
                                    RefForEachSplit.HoldsSplitPoint(
                                        loop,
                                        bodyModel.Compilation.GetSemanticModel(loop.SyntaxTree)
                                    );
            held.Add(new HeldRefLocal(field, isReportedLive || isForEachVariable));
        }

        return held.ToImmutable();
    }

    /// <summary>
    /// The body after its preparation and the first round of the two passes that hoist split points out of
    /// expressions (<see cref="ConditionalEvaluationRewriter"/>, <see cref="WarpInstructionRewriter"/>): what the split
    /// plan of the IR (<c>IrSpillPlanner</c>) is compared with until it replaces them.
    /// </summary>
    internal static BlockSyntax HoistSplitPoints(CSharpSyntaxNode body, bool returnsValue, SemanticModel semanticModel)
    {
        var bodyModel = ResolveBodyModel(body, semanticModel);
        var prepared = PrepareBody(body, returnsValue, bodyModel);
        var conditionalsLowered = new ConditionalEvaluationRewriter(semanticModel: bodyModel).Rewrite(prepared);
        return new WarpInstructionRewriter(bodyModel).Rewrite(conditionalsLowered);
    }

    /// <summary>
    /// <see cref="HoistSplitPoints"/> with the split pass of the IR in front of the two syntax passes, as the first
    /// round runs once the IR writes out the statements it plans.
    /// </summary>
    /// <param name="body">The body of <paramref name="owner"/>, block or expression body.</param>
    /// <param name="returnsValue">Whether <paramref name="owner"/> returns a value.</param>
    /// <param name="semanticModel">A semantic model of the compilation.</param>
    /// <param name="owner">The method that declares <paramref name="body"/>.</param>
    /// <param name="outcomes">What the split pass of the IR did with each statement whose IR statements split.</param>
    /// <param name="form">Where the temporaries live: the frame of the state machine unless said.</param>
    internal static BlockSyntax HoistSplitPointsWithIr(CSharpSyntaxNode body, bool returnsValue,
        SemanticModel semanticModel, IMethodSymbol owner, out IReadOnlyList<IrSplitLoweringOutcome> outcomes,
        IrSpillForm form = IrSpillForm.Frame)
    {
        var bodyModel = ResolveBodyModel(body, semanticModel) ?? semanticModel;
        var names = new LoweringTempNames();
        var irPass = new IrSplitLoweringPass(bodyModel, owner, body, names, form);
        var hoisted = RunStructuredPasses(body, returnsValue, bodyModel, names, irPass, reconvergence: null);
        outcomes = irPass.Outcomes;
        return hoisted;
    }

    /// <summary>The body prepared for the lowering passes, as the lowering prepares it.</summary>
    internal static BlockSyntax Prepare(CSharpSyntaxNode body, bool returnsValue, SemanticModel semanticModel) =>
        PrepareBody(body, returnsValue, ResolveBodyModel(body, semanticModel));

    /// <summary>
    /// Leaves the split pass of the IR out of every lowering of this flow of execution until the result is disposed,
    /// so that the syntax passes alone hoist the split points (a test that compares the generator output with and
    /// without it).
    /// </summary>
    internal static IDisposable WithoutIrSplitLowering()
    {
        var previous = s_withoutIrSplitLowering.Value;
        s_withoutIrSplitLowering.Value = true;
        return new IrSplitLoweringScope(previous);
    }

    private sealed class IrSplitLoweringScope(bool previous) : IDisposable
    {
        public void Dispose() => s_withoutIrSplitLowering.Value = previous;
    }

    // The body as one block that the passes can rewrite: annotated with its original spans and split points, without
    // Stryker's switches, with the pre-lowering expansions applied and labeled statements split from their statements
    private static BlockSyntax PrepareBody(CSharpSyntaxNode body, bool returnsValue, SemanticModel? bodyModel)
    {
        // [WHY] Annotate before wrapping an expression body: the annotations record spans of the original tree, which is
        // how later passes find the symbols of the synthesized block.
        var splitPoints = CollectSplitPoints(body, bodyModel);
        var treeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(bodyModel?.Compilation, body.SyntaxTree);
        var annotatedBody = ToBlock(new SpanAnnotationRewriter(splitPoints, treeOrdinal).Visit(body) ?? body, returnsValue);
        // [WHY] Right after the annotations, which tell where a copied call was written: a call that C# removes
        // takes its split annotations and its arguments with it, before any pass spills or splits them (#1540)
        annotatedBody = RemovedCallEraser.Erase(annotatedBody, bodyModel);
        // [WHY] Before every other pass, which would otherwise lower Stryker's switches (barriers inside them included)
        // into the state machine (#1191)
        annotatedBody = MutantSwitchRemover.Remove(annotatedBody, bodyModel);
        annotatedBody = PreLoweringExpander.Expand(annotatedBody, bodyModel);
        // [WHY] Before the split detaches the label of a statement that holds a split point: the jumps that name it find
        // it by number afterwards (#1990)
        annotatedBody = LabeledJumpMarker.Mark(annotatedBody);
        return LabeledStatementSplitter.Split(annotatedBody);
    }

    private static SemanticModel? ResolveBodyModel(SyntaxNode body, SemanticModel? semanticModel) =>
        semanticModel == null
            ? null
            : semanticModel.SyntaxTree == body.SyntaxTree ||
              !semanticModel.Compilation.ContainsSyntaxTree(body.SyntaxTree)
                ? semanticModel
                : semanticModel.Compilation.GetSemanticModel(body.SyntaxTree);

    private static BlockSyntax ToBlock(SyntaxNode body, bool returnsValue)
    {
        switch (body)
        {
            case BlockSyntax block:
                return block;
            case ArrowExpressionClauseSyntax { Expression: var expression }:
                var spanAnnotations = body.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind);
                return SyntaxFactory.Block(
                        (returnsValue
                            ? (StatementSyntax)SyntaxFactory.ReturnStatement(expression)
                            : SyntaxFactory.ExpressionStatement(expression))
                        .WithAdditionalAnnotations(spanAnnotations))
                    .WithAdditionalAnnotations(spanAnnotations);
            default:
                throw new InvalidOperationException($"Cannot lower a body of kind '{body.Kind()}'.");
        }
    }

    // Maps the span of each call that splits the state machine to its annotation: a call to a device function that
    // suspends (whether its callee returns a value), or a synchronization intrinsic that splits the state machine,
    // decided by symbol however the call is spelled (#503). Lambda bodies that the lowering inlines are included
    // (Gpu.ForUnroll, Gpu.SyncGrid(body), and a Gpu.GridStrideLoop body for a warp shuffle); a call to a suspending
    // device function where the state machine cannot split (SplitPointPlacement) is left without an annotation, so the
    // output builds and the analyzer reports it (GSH0062). Without a semantic model nothing is annotated.
    private static Dictionary<TextSpan, SyntaxAnnotation> CollectSplitPoints(SyntaxNode body, SemanticModel? bodyModel)
    {
        var splitPoints = new Dictionary<TextSpan, SyntaxAnnotation>();
        if (bodyModel == null)
        {
            return splitPoints;
        }

        foreach (var node in body.DescendantNodes())
        {
            if (node is InvocationExpressionSyntax invocation &&
                bodyModel.GetSymbol(invocation) is IMethodSymbol callee &&
                ClassifySplitPoint(callee, bodyModel.Compilation) is { } annotation)
            {
                if (annotation.Kind != LoweringAnnotations.SuspendingCallAnnotationKind ||
                    SplitPointPlacement.FindUnsupportedContext(invocation, bodyModel, isWarpShuffle: false) == null)
                {
                    splitPoints[invocation.Span] = annotation;
                }
            }
        }

        return splitPoints;
    }

    /// <summary>
    /// The annotation of a call of <paramref name="callee"/> that splits the state machine, or <see langword="null"/>.
    /// </summary>
    internal static SyntaxAnnotation? ClassifySplitPoint(IMethodSymbol callee, Compilation compilation)
    {
        if (SuspensionAnalysis.IsSuspendingFunction(callee, compilation))
        {
            return callee.ReturnsVoid
                ? new SyntaxAnnotation(LoweringAnnotations.SuspendingCallAnnotationKind)
                : new SyntaxAnnotation(LoweringAnnotations.SuspendingCallAnnotationKind,
                    LoweringAnnotations.ValueReturningCallAnnotationData);
        }

        return LoweringAnnotations.CreateSyncIntrinsicAnnotation(SyncIntrinsicClassifier.Classify(callee));
    }

    // [WHY] The caller (the launcher, for a kernel) passes the original arguments again on every resume, so every
    // non-ref-struct by-value parameter of a function that splits lives in its frame (#879, #944, #992, #1000).
    private static ImmutableArray<string> FindCopiedValueParameters(IMethodSymbol method)
    {
        var copied = ImmutableArray.CreateBuilder<string>(method.Parameters.Length);
        method.Parameters
            .AsStackEnumerable()
            .Where(static parameter => parameter.RefKind == RefKind.None &&
                                       !parameter.Type.IsRefLikeType)
            .Select(static parameter => parameter.Name)
            .AddTo(copied);
        return copied.ToImmutable();
    }

    private sealed class SpanAnnotationRewriter(Dictionary<TextSpan, SyntaxAnnotation> splitPoints, int treeOrdinal) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            if (node == null)
            {
                return null;
            }

            var visited = base.Visit(node);
            if (!node.HasAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind))
            {
                visited = visited.WithAdditionalAnnotations(
                    new SyntaxAnnotation(
                        LoweringAnnotations.OriginalSpanAnnotationKind,
                        LoweringAnnotations.FormatOriginalSpanData(node, treeOrdinal)));
            }

            return node is InvocationExpressionSyntax && splitPoints.TryGetValue(node.Span, out var splitPoint)
                ? visited.WithAdditionalAnnotations(splitPoint)
                : visited;
        }
    }
}


