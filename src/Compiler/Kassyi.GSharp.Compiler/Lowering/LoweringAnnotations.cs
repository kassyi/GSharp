using Kassyi.GSharp.Compiler.Ir;

namespace Kassyi.GSharp.Compiler.Lowering;

/// <summary>
/// The syntax annotations that the lowering passes attach to the tree they produce. The emitters
/// (<c>StatementTranspilers</c>, <c>ManagedCSharpTranspiler</c>) and the semantic model lookups read them back, so the
/// writer and every reader refer to these constants.
/// </summary>
public static class LoweringAnnotations
{
    /// <summary>Annotation kind that records the span of the original node a lowered node was derived from.</summary>
    public const string OriginalSpanAnnotationKind = "GSharpOriginalSpan";

    /// <summary>Annotation kind that marks a call to a device function that reaches a barrier (see <see cref="SuspensionAnalysis"/>).</summary>
    public const string SuspendingCallAnnotationKind = "GSharpSuspendingCall";

    /// <summary>
    /// Data of a <see cref="SuspendingCallAnnotationKind"/> annotation on a call whose callee returns a value. The state
    /// machine always stores that value, even when the caller discards it.
    /// </summary>
    public const string ValueReturningCallAnnotationData = "Value";

    /// <summary>
    /// Annotation kind that marks a call to a synchronization intrinsic that splits the state machine (a block or grid
    /// barrier, a warp shuffle). The pipeline puts it on the original tree from the symbol of the call
    /// (<see cref="SyncIntrinsicClassifier"/>), so the lowering passes, which work on trees outside the compilation,
    /// recognize the call however it is spelled (a <c>using</c> alias, <c>using static</c>, the full name; #503). The data
    /// is one of <see cref="BlockBarrierAnnotationData"/>, <see cref="GridBarrierAnnotationData"/> and the
    /// <c>Shuffle*AnnotationData</c> constants.
    /// </summary>
    public const string SyncIntrinsicAnnotationKind = "GSharpSyncIntrinsic";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Gpu.SyncThreads()</c>.</summary>
    public const string BlockBarrierAnnotationData = "Block";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Gpu.SyncGrid()</c>.</summary>
    public const string GridBarrierAnnotationData = "Grid";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ShuffleSync</c>.</summary>
    public const string ShuffleSyncAnnotationData = "Shuffle:Sync";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ShuffleDownSync</c>.</summary>
    public const string ShuffleDownAnnotationData = "Shuffle:Down";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ShuffleUpSync</c>.</summary>
    public const string ShuffleUpAnnotationData = "Shuffle:Up";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ShuffleXorSync</c>.</summary>
    public const string ShuffleXorAnnotationData = "Shuffle:Xor";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Gpu.MatchAnySync</c>.</summary>
    public const string MatchAnyAnnotationData = "Shuffle:MatchAny";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Gpu.MatchAllSync</c>.</summary>
    public const string MatchAllAnnotationData = "Shuffle:MatchAll";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.BallotSync</c>.</summary>
    public const string BallotAnnotationData = "Shuffle:Ballot";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.AllSync</c>.</summary>
    public const string AllAnnotationData = "Shuffle:All";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.AnySync</c>.</summary>
    public const string AnyAnnotationData = "Shuffle:Any";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ReduceAddSync</c>.</summary>
    public const string ReduceAddAnnotationData = "Shuffle:ReduceAdd";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ReduceMinSync</c>.</summary>
    public const string ReduceMinAnnotationData = "Shuffle:ReduceMin";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ReduceMaxSync</c>.</summary>
    public const string ReduceMaxAnnotationData = "Shuffle:ReduceMax";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ReduceAndSync</c>.</summary>
    public const string ReduceAndAnnotationData = "Shuffle:ReduceAnd";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ReduceOrSync</c>.</summary>
    public const string ReduceOrAnnotationData = "Shuffle:ReduceOr";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ReduceXorSync</c>.</summary>
    public const string ReduceXorAnnotationData = "Shuffle:ReduceXor";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Gpu.SyncWarp</c>.</summary>
    public const string SyncWarpAnnotationData = "Shuffle:SyncWarp";

    /// <summary>Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on <c>Warp.ActiveMask</c>.</summary>
    public const string ActiveMaskAnnotationData = "Shuffle:ActiveMask";

    /// <summary>
    /// Data of a <see cref="SyncIntrinsicAnnotationKind"/> annotation on the reconvergence point that
    /// <see cref="ReconvergenceInserter"/> puts after a branch or loop: the lanes that entered it wait there for each
    /// other.
    /// </summary>
    public const string ReconvergeAnnotationData = "Reconverge";

    /// <summary>
    /// Annotation kind that marks a <c>return</c> the state machine inserts to suspend (after storing the next state), as
    /// opposed to a <c>return</c> of the user's code. Emitters leave it as a plain suspension instead of finishing the
    /// thread or completing the device function call.
    /// </summary>
    public const string StateMachineReturnAnnotationKind = "StateMachineReturn";

    /// <summary>Annotation kind that marks the root block of a state machine with a split point (#944).</summary>
    public const string SplitStateMachineAnnotationKind = "GSharpSplitStateMachine";

    /// <summary>Annotation that marks the root block of a state machine with a split point.</summary>
    public static readonly SyntaxAnnotation SplitStateMachineAnnotation = new(SplitStateMachineAnnotationKind);

    /// <summary>
    /// Annotation kind that marks a lowered <c>foreach</c> array/span source receiver
    /// (<c>__gsharp_foreach_src_&lt;id&gt;</c>) so <c>.Length</c> (<c>.Count</c> of a segment) emits as <c>.length</c>.
    /// </summary>
    public const string ForEachArraySourceAnnotationKind = "GSharpForEachArraySource";

    /// <summary>
    /// Annotation kind that marks an expression of a lowered tree that the transpiler writes through the null check of a
    /// C# array read (<c>ArrayNullCheck</c>, #706); its data is the place of the user's expression. Set on the source of
    /// a lowered <c>foreach</c>, which C# checks once at the loop entry.
    /// </summary>
    public const string ArrayNullCheckAnnotationKind = "GSharpArrayNullCheck";

    /// <summary>
    /// Annotation kind of the source of a lowered <c>foreach</c> over an <c>ArraySegment&lt;T&gt;</c>, which the
    /// transpiler writes through the check of a default segment (<c>InvalidOperationException</c>); its data is the
    /// place of the user's expression.
    /// </summary>
    public const string SegmentCheckAnnotationKind = "GSharpSegmentCheck";

    /// <summary>
    /// Annotation kind that marks a lowered <c>foreach</c> loop index declarator
    /// (<c>__gsharp_foreach_i_&lt;id&gt;</c>) as <see cref="int"/> when hoisted into a context struct.
    /// </summary>
    public const string ForEachIndexAnnotationKind = "GSharpForEachIndex";

    /// <summary>
    /// Annotation kind that marks a synthesized <see cref="BlockSyntax"/> whose C++ scope braces must be preserved by
    /// <c>RoslynToCudaVisitor.VisitBlock</c>.
    /// </summary>
    public const string ScopedBlockAnnotationKind = "GSharpScopedBlock";

    /// <summary>
    /// Annotation kind that marks the declarator of an argument temporary (<c>__gsharp_arg_temp_&lt;n&gt;</c>) of a
    /// suspending call or a warp shuffle. Its hoisted field takes the type the argument converts to (the parameter's), not
    /// the argument's own type, so that the temporary passes wherever the argument did.
    /// </summary>
    public const string ArgumentTempAnnotationKind = "GSharpArgumentTemp";

    /// <summary>
    /// Annotation kind that marks the declarator, and each use, of a reference that a lowering pass declared
    /// (<c>ref var __gsharp_ref_temp_&lt;n&gt; = ref ...;</c>, <see cref="Kassyi.GSharp.Compiler.Ir.Splitting.IrSpillReference"/>). The reference is not
    /// in the source, so no symbol says that it is a ref local; the transpiler reads the mark instead
    /// (<c>RefLocals.IsCompilerMade</c>), and takes its type from the spilled type span of the declarator.
    /// </summary>
    public const string RefTempAnnotationKind = "GSharpRefTemp";

    /// <summary>
    /// Annotation kind that records the span of the original expression that a lowering temporary
    /// (<c>__gsharp_arg_temp_&lt;n&gt;</c>, <c>__gsharp_warp_temp_&lt;n&gt;</c>, <c>__gsharp_call_temp_&lt;n&gt;</c>) was
    /// spilled from, so that <see cref="SemanticModelExtensions.GetTypeSymbol"/> and
    /// <see cref="SemanticModelExtensions.GetConvertedTypeSymbol"/> can resolve the temporary's type without colliding with
    /// <see cref="OriginalSpanAnnotationKind"/> symbol identity.
    /// </summary>
    public const string SpilledTypeSpanAnnotationKind = "GSharp.SpilledTypeSpan";

    /// <summary>
    /// Marks a statement that the split pass of the IR wrote out (<see cref="IrSplitLoweringPass"/>): every operand C#
    /// evaluates before a split is already in a temporary and every split is at the top of its statement, so the
    /// syntax-based passes that hoist split points out of expressions leave it as it is.
    /// </summary>
    public const string IrLoweredAnnotationKind = "GSharpIrLowered";

    /// <summary>
    /// Annotation kind that <see cref="LabeledJumpMarker"/> puts on a loop or <c>switch</c> statement that a labeled
    /// <c>break</c> or <c>continue</c> names and that holds a split point, and on each of those jumps, with the same number
    /// as data: <see cref="LabeledStatementSplitter"/> detaches the label from such a statement, so the jumps find their
    /// target by this number, not by the name.
    /// </summary>
    public const string LabeledJumpTargetAnnotationKind = "GSharpLabeledJumpTarget";

    /// <summary>
    /// Copies the <see cref="OriginalSpanAnnotationKind"/> annotations of <paramref name="original"/>, the node that
    /// <paramref name="node"/> replaces, onto <paramref name="node"/>, so that a diagnostic on it is reported at the
    /// user's source.
    /// </summary>
    public static TNode WithOriginalSpanFrom<TNode>(this TNode node, SyntaxNode original) where TNode : SyntaxNode =>
        node.WithAdditionalAnnotations(original.GetAnnotations(OriginalSpanAnnotationKind));

    /// <summary>
    /// Attaches a <see cref="SpilledTypeSpanAnnotationKind"/> annotation to <paramref name="node"/> carrying the original
    /// span of <paramref name="original"/> (from its existing <see cref="SpilledTypeSpanAnnotationKind"/>, its
    /// <see cref="OriginalSpanAnnotationKind"/>, or its current syntax span).
    /// </summary>
    public static TNode WithSpilledTypeSpanFrom<TNode>(
        this TNode node,
        SyntaxNode original,
        Compilation? compilation = null) where TNode : SyntaxNode
    {
        if (node.HasAnnotations(SpilledTypeSpanAnnotationKind))
        {
            return node;
        }

        foreach (var existingSpilled in original.GetAnnotations(SpilledTypeSpanAnnotationKind))
        {
            return node.WithAdditionalAnnotations(existingSpilled);
        }

        foreach (var existingOriginal in original.GetAnnotations(OriginalSpanAnnotationKind))
        {
            if (existingOriginal.Data is { Length: > 0 } existingData)
            {
                return node.WithAdditionalAnnotations(new SyntaxAnnotation(SpilledTypeSpanAnnotationKind, existingData));
            }
        }

        if (original.Span.Length > 0)
        {
            var treeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, original.SyntaxTree);
            return node.WithAdditionalAnnotations(
                new SyntaxAnnotation(SpilledTypeSpanAnnotationKind, FormatOriginalSpanData(original, treeOrdinal)));
        }

        return node;
    }

    /// <summary>
    /// The <see cref="SyncIntrinsicAnnotationKind"/> annotation for a call to <paramref name="intrinsic"/>, or
    /// <see langword="null"/> when the intrinsic does not split the state machine.
    /// </summary>
    internal static SyntaxAnnotation? CreateSyncIntrinsicAnnotation(SyncIntrinsicInfo intrinsic)
    {
        if (!intrinsic.SplitsStateMachine)
        {
            return null;
        }

        var data = intrinsic.Kind switch
        {
            SyncIntrinsicKind.BlockBarrier => BlockBarrierAnnotationData,
            SyncIntrinsicKind.GridBarrier => GridBarrierAnnotationData,
            SyncIntrinsicKind.WarpShuffle => intrinsic.Shuffle switch
            {
                WarpShuffleKind.Sync => ShuffleSyncAnnotationData,
                WarpShuffleKind.Down => ShuffleDownAnnotationData,
                WarpShuffleKind.Up => ShuffleUpAnnotationData,
                WarpShuffleKind.Xor => ShuffleXorAnnotationData,
                WarpShuffleKind.MatchAny => MatchAnyAnnotationData,
                WarpShuffleKind.MatchAll => MatchAllAnnotationData,
                WarpShuffleKind.Ballot => BallotAnnotationData,
                WarpShuffleKind.All => AllAnnotationData,
                WarpShuffleKind.Any => AnyAnnotationData,
                WarpShuffleKind.ReduceAdd => ReduceAddAnnotationData,
                WarpShuffleKind.ReduceMin => ReduceMinAnnotationData,
                WarpShuffleKind.ReduceMax => ReduceMaxAnnotationData,
                WarpShuffleKind.ReduceAnd => ReduceAndAnnotationData,
                WarpShuffleKind.ReduceOr => ReduceOrAnnotationData,
                WarpShuffleKind.ReduceXor => ReduceXorAnnotationData,
                WarpShuffleKind.SyncWarp => SyncWarpAnnotationData,
                WarpShuffleKind.ActiveMask => ActiveMaskAnnotationData,
                _ => null
            },
            _ => null
        };
        return data == null ? null : new SyntaxAnnotation(SyncIntrinsicAnnotationKind, data);
    }

    /// <summary>
    /// The annotation of a call whose split the classify pass of the IR decided, as the lowering puts it on the
    /// invocation; <see langword="null"/> for a call that does not split.
    /// </summary>
    /// <param name="split">The split of the call.</param>
    /// <param name="returnsVoid">
    /// Whether the callee returns no value (a suspending call that returns one is marked).
    /// </param>
    internal static SyntaxAnnotation? CreateSplitAnnotation(IrSplit split, bool returnsVoid) => split.Kind switch
    {
        IrSplitKind.None => null,
        IrSplitKind.SuspendingCall => returnsVoid
            ? new SyntaxAnnotation(SuspendingCallAnnotationKind)
            : new SyntaxAnnotation(SuspendingCallAnnotationKind, ValueReturningCallAnnotationData),
        IrSplitKind.BlockBarrier => CreateSyncIntrinsicAnnotation(
            new SyncIntrinsicInfo(SyncIntrinsicKind.BlockBarrier, SyncScope.Block, true, false)),
        IrSplitKind.GridBarrier => CreateSyncIntrinsicAnnotation(
            new SyncIntrinsicInfo(SyncIntrinsicKind.GridBarrier, SyncScope.Grid, true, false)),
        IrSplitKind.WarpShuffle => CreateSyncIntrinsicAnnotation(
            new SyncIntrinsicInfo(SyncIntrinsicKind.WarpShuffle, SyncScope.Warp, true, true, split.Shuffle)),
        _ => throw new ArgumentOutOfRangeException(nameof(split), split.Kind, "Unknown split kind.")
    };

    /// <summary>Formats the <see cref="OriginalSpanAnnotationKind"/> payload for <paramref name="node"/>.</summary>
    public static string FormatOriginalSpanData(SyntaxNode node, int treeOrdinal = -1, int region = 0) =>
        FormatOriginalSpanData(node.SpanStart, node.Span.Length, treeOrdinal, region);

    /// <summary>Formats an <see cref="OriginalSpanAnnotationKind"/> payload from its component integers.</summary>
    public static string FormatOriginalSpanData(int start, int length, int treeOrdinal = -1, int region = 0)
    {
        if (region > 0)
        {
            return $"{start},{length},{(treeOrdinal >= 0 ? treeOrdinal : -1)},{region}";
        }

        return treeOrdinal >= 0
            ? $"{start},{length},{treeOrdinal}"
            : $"{start},{length}";
    }

    /// <summary>
    /// Parses an <see cref="OriginalSpanAnnotationKind"/> payload of 2, 3, or 4 comma-separated integers
    /// (<c>"{start},{length}[,{treeOrdinal}[,{region}]]"</c>).
    /// </summary>
    public static bool TryParseOriginalSpanData(
        string? data,
        out int start,
        out int length,
        out int treeOrdinal,
        out int region)
    {
        start = 0;
        length = 0;
        treeOrdinal = -1;
        region = 0;

        if (data is not { Length: > 0 })
        {
            return false;
        }

        var firstComma = data.IndexOf(',');
        if (firstComma <= 0 || !int.TryParse(data[..firstComma], out start))
        {
            return false;
        }

        var rest = data[(firstComma + 1)..];
        var secondComma = rest.IndexOf(',');
        if (secondComma < 0)
        {
            return int.TryParse(rest, out length);
        }

        if (!int.TryParse(rest[..secondComma], out length))
        {
            return false;
        }

        var afterSecond = rest[(secondComma + 1)..];
        var thirdComma = afterSecond.IndexOf(',');
        if (thirdComma < 0)
        {
            return int.TryParse(afterSecond, out treeOrdinal);
        }

        if (!int.TryParse(afterSecond[..thirdComma], out treeOrdinal) ||
            !int.TryParse(afterSecond[(thirdComma + 1)..], out region))
        {
            return false;
        }

        if (region < 0)
        {
            region = 0;
        }

        return true;
    }

    /// <summary>
    /// Stamps <paramref name="region"/> onto the <see cref="OriginalSpanAnnotationKind"/> annotations of declarations
    /// introduced within <paramref name="copy"/> and of <see cref="SimpleNameSyntax"/> references that bind to those
    /// declarations, leaving references to outer declarations untouched.
    /// </summary>
    public static TNode StampRegion<TNode>(TNode copy, int region, SemanticModel? model) where TNode : SyntaxNode
    {
        if (region <= 0)
        {
            return copy;
        }

        HashSet<ISymbol>? declaredSymbols = null;
        if (model != null)
        {
            declaredSymbols = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            foreach (var node in copy.DescendantNodesAndSelf())
            {
                if (IsDeclarationNode(node) &&
                    node.HasAnnotations(OriginalSpanAnnotationKind) &&
                    model.GetDeclaredSymbol<ISymbol>(node) is { } symbol)
                {
                    declaredSymbols.Add(symbol.OriginalDefinition);
                }
            }
        }

        var stamper = new RegionStamper(region, model, declaredSymbols);
        return stamper.Visit(copy) as TNode ?? copy;
    }

    private static bool IsDeclarationNode(SyntaxNode node) =>
        node is ParameterSyntax
            or VariableDeclaratorSyntax
            or SingleVariableDesignationSyntax
            or ForEachStatementSyntax
            or LocalFunctionStatementSyntax
            or LabeledStatementSyntax
            or CatchDeclarationSyntax;

    private static TNode ReplaceRegionOnNode<TNode>(TNode node, int region) where TNode : SyntaxNode
    {
        foreach (var ann in node.GetAnnotations(OriginalSpanAnnotationKind))
        {
            if (TryParseOriginalSpanData(ann.Data, out var start, out var length, out var treeOrdinal, out _))
            {
                var updated = new SyntaxAnnotation(
                    OriginalSpanAnnotationKind,
                    FormatOriginalSpanData(start, length, treeOrdinal, region));
                return node
                    .WithoutAnnotations(OriginalSpanAnnotationKind)
                    .WithAdditionalAnnotations(updated);
            }
        }

        return node;
    }

    private sealed class RegionStamper(
        int region,
        SemanticModel? model,
        HashSet<ISymbol>? declaredSymbols) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            if (node == null)
            {
                return null;
            }

            var visited = base.Visit(node);
            if (visited == null || !visited.HasAnnotations(OriginalSpanAnnotationKind))
            {
                return visited;
            }

            if (IsDeclarationNode(visited))
            {
                return ReplaceRegionOnNode(visited, region);
            }

            if (visited is SimpleNameSyntax simpleName)
            {
                if (model == null)
                {
                    return ReplaceRegionOnNode(visited, region);
                }

                var symbol = (model.GetSymbol(simpleName) ?? model.GetDeclaredSymbol<ISymbol>(simpleName))?.OriginalDefinition;
                if (symbol != null && declaredSymbols != null && declaredSymbols.Contains(symbol))
                {
                    return ReplaceRegionOnNode(visited, region);
                }
            }

            return visited;
        }
    }

    /// <summary>
    /// Attaches <see cref="OriginalSpanAnnotationKind"/> to every descendant node of <paramref name="node"/> that does
    /// not already carry one, using each node's current span and, when <paramref name="compilation"/> contains the
    /// node's <see cref="SyntaxTree"/>, the 0-based syntax-tree ordinal.
    /// </summary>
    public static TNode AnnotateOriginalSpans<TNode>(TNode node, Compilation? compilation = null) where TNode : SyntaxNode
    {
        var treeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, node.SyntaxTree);
        var annotator = treeOrdinal >= 0 ? new SpanAnnotator(treeOrdinal, OriginalSpanAnnotationKind) : s_spanAnnotator;
        return annotator.Visit(node) as TNode ?? node;
    }

    /// <summary>
    /// Attaches an annotation of <paramref name="annotationKind"/> with the data of the original-span annotation
    /// (<see cref="FormatOriginalSpanData(SyntaxNode, int, int)"/>) to every descendant node of
    /// <paramref name="node"/> that does not already carry one, as <see cref="AnnotateOriginalSpans"/> does for its
    /// kind.
    /// </summary>
    public static TNode AnnotateSpans<TNode>(TNode node, Compilation? compilation, string annotationKind)
        where TNode : SyntaxNode
    {
        var treeOrdinal = SemanticModelExtensions.GetSyntaxTreeOrdinal(compilation, node.SyntaxTree);
        return new SpanAnnotator(treeOrdinal, annotationKind).Visit(node) as TNode ?? node;
    }

    private static readonly SpanAnnotator s_spanAnnotator = new(-1, OriginalSpanAnnotationKind);

    private sealed class SpanAnnotator(int treeOrdinal, string annotationKind) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            if (node == null)
            {
                return null;
            }

            var visited = base.Visit(node);
            return node.HasAnnotations(annotationKind)
                ? visited
                : visited.WithAdditionalAnnotations(
                    new SyntaxAnnotation(annotationKind, FormatOriginalSpanData(node, treeOrdinal)));
        }
    }
}
