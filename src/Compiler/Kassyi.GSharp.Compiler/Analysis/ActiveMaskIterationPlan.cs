namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Planned CUDA iteration keys for <c>Warp.ActiveMask()</c> calls inside loops of one method body.
/// </summary>
internal sealed class ActiveMaskIterationPlan
{
    public static readonly ActiveMaskIterationPlan Empty = new(
        ImmutableArray<KeyedLoop>.Empty,
        0,
        0,
        -1,
        new Dictionary<InvocationExpressionSyntax, ImmutableArray<IterationKey>>(),
        new Dictionary<TextSpan, ImmutableArray<IterationKey>>(),
        new Dictionary<StatementSyntax, ImmutableArray<int>>(),
        new Dictionary<LabeledStatementSyntax, ImmutableArray<int>>(),
        new Dictionary<SwitchStatementSyntax, ImmutableArray<int>>(),
        new Dictionary<StatementSyntax, int>(),
        new Dictionary<LabeledStatementSyntax, ImmutableArray<int>>(),
        new Dictionary<SwitchSectionSyntax, int>());

    /// <summary>
    /// The plan of a body with no keyed loop that numbers its counters from <paramref name="firstCounter"/>: a body that is
    /// written in place inside it continues from there, so that it never declares a counter that this one names.
    /// </summary>
    public static ActiveMaskIterationPlan EmptyFrom(int firstCounter) =>
        firstCounter == 0
            ? Empty
            : new ActiveMaskIterationPlan(
                ImmutableArray<KeyedLoop>.Empty,
                firstCounter,
                0,
                -1,
                new Dictionary<InvocationExpressionSyntax, ImmutableArray<IterationKey>>(),
                new Dictionary<TextSpan, ImmutableArray<IterationKey>>(),
                new Dictionary<StatementSyntax, ImmutableArray<int>>(),
                new Dictionary<LabeledStatementSyntax, ImmutableArray<int>>(),
                new Dictionary<SwitchStatementSyntax, ImmutableArray<int>>(),
                new Dictionary<StatementSyntax, int>(),
                new Dictionary<LabeledStatementSyntax, ImmutableArray<int>>(),
                new Dictionary<SwitchSectionSyntax, int>());

    private readonly int _treeOrdinal;
    private readonly Dictionary<InvocationExpressionSyntax, ImmutableArray<IterationKey>> _callKeys;
    private readonly Dictionary<TextSpan, ImmutableArray<IterationKey>> _callKeysBySpan;
    private readonly Dictionary<StatementSyntax, ImmutableArray<int>> _resetCounters;
    private readonly Dictionary<LabeledStatementSyntax, ImmutableArray<int>> _postLabelResetCounters;
    private readonly Dictionary<SwitchStatementSyntax, ImmutableArray<int>> _switchResets;
    private readonly Dictionary<StatementSyntax, int> _loopCounters;
    private readonly Dictionary<LabeledStatementSyntax, ImmutableArray<int>> _labelCounters;
    private readonly Dictionary<SwitchSectionSyntax, int> _switchSectionCounters;

    internal ActiveMaskIterationPlan(
        ImmutableArray<KeyedLoop> keyedLoops,
        int firstCounter,
        int counterCount,
        int treeOrdinal,
        Dictionary<InvocationExpressionSyntax, ImmutableArray<IterationKey>> callKeys,
        Dictionary<TextSpan, ImmutableArray<IterationKey>> callKeysBySpan,
        Dictionary<StatementSyntax, ImmutableArray<int>> resetCounters,
        Dictionary<LabeledStatementSyntax, ImmutableArray<int>> postLabelResetCounters,
        Dictionary<SwitchStatementSyntax, ImmutableArray<int>> switchResets,
        Dictionary<StatementSyntax, int> loopCounters,
        Dictionary<LabeledStatementSyntax, ImmutableArray<int>> labelCounters,
        Dictionary<SwitchSectionSyntax, int> switchSectionCounters)
    {
        KeyedLoops = keyedLoops;
        FirstCounter = firstCounter;
        CounterCount = counterCount;
        _treeOrdinal = treeOrdinal;
        _callKeys = callKeys;
        _callKeysBySpan = callKeysBySpan;
        _resetCounters = resetCounters;
        _postLabelResetCounters = postLabelResetCounters;
        _switchResets = switchResets;
        _loopCounters = loopCounters;
        _labelCounters = labelCounters;
        _switchSectionCounters = switchSectionCounters;
    }

    /// <summary>All keyed loops of the method, ordered from outermost to innermost.</summary>
    public ImmutableArray<KeyedLoop> KeyedLoops { get; }

    /// <summary>
    /// The number of the first counter of the plan. A body that is written in place in a method (the body of a
    /// <c>Gpu.ForUnroll</c> or the like) numbers its counters on from those of the plan around it, so that the keys of the
    /// loops around it, which it names, are not hidden by a counter of the same number declared in the body.
    /// </summary>
    public int FirstCounter { get; }

    /// <summary>Number of 64-bit <c>Counter</c> locals to declare at the start of the body, from <see cref="FirstCounter"/>.</summary>
    public int CounterCount { get; }

    /// <summary>
    /// Gets the iteration keys that apply to <paramref name="call"/>, ordered outermost loop first.
    /// </summary>
    public bool TryGetKeys(InvocationExpressionSyntax call, out ImmutableArray<IterationKey> keys)
    {
        if (_callKeys.TryGetValue(call, out keys))
        {
            return true;
        }

        if (_treeOrdinal >= 0 && _callKeysBySpan.Count > 0)
        {
            foreach (var annotation in call.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind))
            {
                if (LoweringAnnotations.TryParseOriginalSpanData(
                        annotation.Data,
                        out var start,
                        out var length,
                        out var treeOrdinal,
                        out var region) &&
                    region == 0 &&
                    treeOrdinal == _treeOrdinal &&
                    _callKeysBySpan.TryGetValue(new TextSpan(start, length), out keys))
                {
                    return true;
                }
            }
        }

        keys = ImmutableArray<IterationKey>.Empty;
        return false;
    }

    /// <summary>Gets the counter indices that must be reset immediately before <paramref name="statement"/>.</summary>
    public bool TryGetResetCounters(StatementSyntax statement, out ImmutableArray<int> counters)
    {
        if (TryGetPlanned(_resetCounters, statement, out counters))
        {
            return true;
        }

        counters = ImmutableArray<int>.Empty;
        return false;
    }

    /// <summary>Gets the counter indices that must be reset immediately after <paramref name="label"/>.</summary>
    public bool TryGetPostLabelResetCounters(LabeledStatementSyntax label, out ImmutableArray<int> counters)
    {
        if (TryGetPlanned(_postLabelResetCounters, label, out counters))
        {
            return true;
        }

        counters = ImmutableArray<int>.Empty;
        return false;
    }

    /// <summary>Gets the counter indices that must be reset before <paramref name="switchStatement"/>.</summary>
    public bool TryGetSwitchResets(SwitchStatementSyntax switchStatement, out ImmutableArray<int> counters)
    {
        if (TryGetPlanned(_switchResets, switchStatement, out counters))
        {
            return true;
        }

        counters = ImmutableArray<int>.Empty;
        return false;
    }

    /// <summary>Gets the counter index incremented at the top of structured <paramref name="loop"/>'s body.</summary>
    public bool TryGetLoopCounter(StatementSyntax loop, out int counterIndex) =>
        TryGetPlanned(_loopCounters, loop, out counterIndex);

    /// <summary>Gets the counter indices incremented immediately after <paramref name="label"/>.</summary>
    public bool TryGetLabelCounters(LabeledStatementSyntax label, out ImmutableArray<int> counters)
    {
        if (TryGetPlanned(_labelCounters, label, out counters))
        {
            return true;
        }

        counters = ImmutableArray<int>.Empty;
        return false;
    }

    /// <summary>Gets the counter index incremented at the entry of cyclic <paramref name="section"/>.</summary>
    public bool TryGetSwitchSectionCounter(SwitchSectionSyntax section, out int counterIndex) =>
        TryGetPlanned(_switchSectionCounters, section, out counterIndex);

    // [WHY] A statement that a rewrite copied (a Gpu.SyncGrid body that holds a return, the body of a foreach that the
    // compiler inlines from an iterator) is emitted as a copy, which is not the node that was planned. The copy keeps the
    // original-span annotation, so it is found by the planned node of the same kind at that span, as a call is found by span.
    // The region of the annotation is not looked at: it only tells the copies of a declaration (a label of an inlined
    // iterator body) apart for their names, and every copy of the node is one node of the plan
    private bool TryGetPlanned<TNode, TValue>(
        Dictionary<TNode, TValue> planned,
        TNode node,
        [MaybeNullWhen(false)] out TValue value)
        where TNode : SyntaxNode
    {
        if (planned.TryGetValue(node, out value))
        {
            return true;
        }

        if (_treeOrdinal >= 0 && planned.Count > 0)
        {
            foreach (var annotation in node.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind))
            {
                if (!LoweringAnnotations.TryParseOriginalSpanData(
                        annotation.Data,
                        out var start,
                        out var length,
                        out var treeOrdinal,
                        out _) ||
                    treeOrdinal != _treeOrdinal)
                {
                    continue;
                }

                var span = new TextSpan(start, length);
                foreach (var pair in planned)
                {
                    if (pair.Key.RawKind == node.RawKind && pair.Key.Span == span)
                    {
                        value = pair.Value;
                        return true;
                    }
                }
            }
        }

        value = default;
        return false;
    }
}
