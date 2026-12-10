using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Follows, for a <see cref="UniformityAnalysis"/>, how far the memory that the threads share may differ since it was
/// last written, so that an element read with a uniform index is as variant as its memory.
/// </summary>
/// <remarks>
/// The design (the values, what writes and what lowers them, the call summaries) is in
/// <c>docs/spec/en/02_architecture/05_uniformity_analysis.md</c>; what it does not follow is listed on GSH0083.md.
/// The memories are in <see cref="MemoryValues"/>, what the locals refer to in <see cref="MemoryReferences"/>; the
/// walks that fill and read them are <see cref="MemoryRecording"/>, <see cref="MemoryResolver"/> and
/// <see cref="MemoryCallEffects"/>.
/// </remarks>
/// <param name="recorder">The recorder whose nodes get the events and whose values the memory follows.</param>
internal sealed class MemoryUniformity(UniformityRecorder recorder)
{
    private readonly MemoryValues _values = new(recorder);

    private readonly MemoryReferences _references = new();

    private readonly Dictionary<IInvocationOperation, ImmutableArray<MemoryCallTarget>> _callTargets = new();

    // What each call may write, read on first use
    private readonly Dictionary<IInvocationOperation, MemoryCallEffect> _callEffects = new();

    // Whether every memory value stays attached to the variable it was read from (RepointsFields)
    private readonly FieldAttachment _attachment = new();

    // The memories that refer to each other in the flow (GetFlowGroups), built on first use
    private int[][]? _flowGroups;

    /// <summary>The number of values the memory takes.</summary>
    public int Count => _values.Count;

    /// <summary>
    /// Node 0: defines the value that says whether a barrier lies on every path from the start of
    /// <paramref name="method"/>.
    /// </summary>
    // It starts Block and barriers lower it like memory; as values merge by union, it stays below Block only where
    // every path waited (a must value, read at the exit by Summarize)
    public void OnStart(IMethodSymbol method, int node)
    {
        var barrierOnEveryPath = _values.DefineBarrierOnEveryPath(method);
        AddEvent(node, new UniformityEvent(UniformityEventKind.Define, null, null, null, barrierOnEveryPath,
            ThreadVariance.Block));
    }

    /// <summary>
    /// An assignment: binds a ref local, copies a reference to memory into a local, or writes a location.
    /// </summary>
    public void AddAssignment(IAssignmentOperation assignment, int node)
    {
        switch (assignment)
        {
            case ISimpleAssignmentOperation { IsRef: true, Target: ILocalReferenceOperation { Local: var refLocal } }:
                MemoryRecording.Bind(_values, _references, refLocal, assignment.Value);
                return;
            case ISimpleAssignmentOperation { Target: ILocalReferenceOperation { Local: { IsRef: false } local } }
                when IsMemoryType(local.Type):
                MemoryRecording.Hold(_values, _references, local, assignment.Value);
                return;
            default:
                AddWrite(assignment.Target, node);
                return;
        }
    }

    /// <summary>A flow capture: what it refers to, when it holds a reference to memory.</summary>
    public void AddCapture(IFlowCaptureOperation capture) => MemoryRecording.Capture(_values, _references, capture);

    /// <summary>
    /// <paramref name="target"/> written. A write is an assignment, compound assignment, increment or deconstruction
    /// whose target is a location of memory: an element (<c>arr[i]</c>, <c>span[i]</c>, <c>shared[i]</c>), a field or
    /// auto-property of one (<c>arr[i].X</c>), a property or indexer of one whose setter is not readonly
    /// (<c>arr[i][0]</c>), a ref local bound to one, a <c>ref</c> / <c>out</c> parameter, or the result of a device
    /// function that returns by reference.
    /// </summary>
    public void AddWrite(IOperation target, int node)
    {
        target = ContainingLocation(target);
        if (target is ITupleOperation tuple)
        {
            AddTupleWrites(tuple, node);
            return;
        }

        // A location captured before the value branches (a[i] = c ? x : y) is written through its capture
        if (IsLocation(target) || target is IFlowCaptureReferenceOperation)
        {
            MemoryRecording.AllocateLocation(_values, target);
            AddEvent(node, new UniformityEvent(UniformityEventKind.MemoryWrite, target, null, null,
                Variance: ThreadVariance.Block));
        }
    }

    // (a[i], b[j]) = ...: each element of the deconstruction
    private void AddTupleWrites(ITupleOperation tuple, int node)
    {
        foreach (var element in tuple.Elements)
        {
            AddWrite(element, node);
        }
    }

    /// <summary>
    /// A call: the barrier that the device function passes on every path, then what it writes (its by-reference
    /// locations, and when it may write memory, the memory of its receiver, arguments and struct fields).
    /// </summary>
    public void AddCall(IInvocationOperation invocation, int node)
    {
        if (GpuMacroClassifier.Classify(invocation.TargetMethod) is
            { Kind: GpuMacroKind.ForUnroll or GpuMacroKind.SyncGrid, HasBody: true })
        {
            return;
        }

        _callTargets[invocation] = MemoryRecording.CollectCallTargets(_values, invocation);
        _values.DefineUnfollowed();
        AddEvent(node, new UniformityEvent(UniformityEventKind.MemoryCall, invocation, null, null));
    }

    /// <summary>A top-level operation: whether each memory value it uses stays attached (FieldAttachment).</summary>
    public void AddTopOperation(IOperation operation)
    {
        var known = _attachment.Aliases.Count;
        var knownTypes = _attachment.RefArgumentTypes.Count;
        _attachment.AddTopOperation(operation);
        for (var i = known; i < _attachment.Aliases.Count; i++)
        {
            MemoryRecording.AllocateAlias(_values, _attachment.Aliases[i].Assignment);
        }

        for (var i = knownTypes; i < _attachment.RefArgumentTypes.Count; i++)
        {
            MemoryRecording.AllocateFields(_values, _attachment.RefArgumentTypes[i]);
        }
    }

    /// <summary>
    /// Whether the fields may detach, whether a struct that holds memory may leave the method, and the aliases callees
    /// make in the structs it passes them by ref (<see cref="FieldAttachment.Check"/>).
    /// </summary>
    public FieldCheck CheckFields(UniformityValueReader reader) => _attachment.Check(reader);

    /// <summary>
    /// A block or grid barrier: what was written before it is the same for every thread that waited at it.
    /// </summary>
    public void AddSync(SyncScope scope, int node) =>
        AddEvent(node, new UniformityEvent(UniformityEventKind.MemorySync, null, null, null,
            Variance: scope == SyncScope.Grid ? ThreadVariance.Uniform : ThreadVariance.Grid));

    /// <summary>What a memory event does to <paramref name="current"/>.</summary>
    public void Apply(UniformityEvent memoryEvent, ThreadVariance[] current, UniformityValueReader reader,
        Compilation compilation)
    {
        switch (memoryEvent)
        {
            case { Kind: UniformityEventKind.MemoryWrite, Operation: { } target }:
                ApplyWrite(target, memoryEvent.Variance, current);
                break;
            case { Kind: UniformityEventKind.MemorySync }:
                _values.Sync(memoryEvent.Variance, current);
                break;
            case { Kind: UniformityEventKind.MemoryCall, Operation: IInvocationOperation invocation }:
                ApplyCall(invocation, current, reader, compilation);
                break;
        }

        // A write through one member of an alias group writes the memory of every member
        MemoryAliasGroups.Merge(GetFlowGroups(reader), current);
    }

    private void ApplyWrite(IOperation target, ThreadVariance variance, ThreadVariance[] current) =>
        MemoryCallEffects.Write(MemoryResolver.Resolve(_values, _references, target), variance, current);

    private void ApplyCall(IInvocationOperation invocation, ThreadVariance[] current, UniformityValueReader reader,
        Compilation compilation) =>
        MemoryCallEffects.Apply(_values, _references, _callTargets[invocation],
            GetCallEffect(invocation, reader, compilation), current);

    /// <summary>
    /// A read of a location (an element, a ref local, the result of a device function that returns by reference): how
    /// far the memory it reaches may differ since it was last written.
    /// </summary>
    // Shared memory belongs to one block, so its elements are never more than block-uniform. A write the analysis does
    // not follow may reach any memory, also one that nothing in this method writes and so has no value of its own (an
    // input only read), so every read also reads the unfollowed memory
    public ThreadVariance Read(IOperation location, ThreadVariance[] current)
    {
        var variance = _values.Unfollowed >= 0 ? current[_values.Unfollowed] : ThreadVariance.Uniform;
        foreach (var memory in MemoryResolver.Resolve(_values, _references, location))
        {
            variance |= _values.IsShared(memory) ? current[memory] | ThreadVariance.Grid : current[memory];
        }

        return variance;
    }

    /// <summary>
    /// How far the memory of each parameter of <paramref name="method"/>, and of each field it names, may differ where
    /// it returns, and the barrier that every path to its return passes, from the state <paramref name="exit"/> at its
    /// exit (<see cref="MemoryValues.Summarize"/>), with the memories of each alias merged; whether its fields detach
    /// (<paramref name="check"/>, or an alias it cannot merge), and the aliases it passes on to its caller.
    /// </summary>
    public MemorySummary Summarize(IMethodSymbol method, ThreadVariance[] exit, FieldCheck check)
    {
        if (check.Detaches || !TryGetAliasGroups(check, out var groups, out var exported))
        {
            return Complete(_values.Summarize(method, exit, repointsFields: true), true, []);
        }

        // A field made to refer to the memory of a value refers to that memory, so each gets what the method leaves in
        // the other
        var merged = exit;
        if (groups.Count > 0)
        {
            merged = (ThreadVariance[])exit.Clone();
            MemoryAliasGroups.Merge(MemoryAliasGroups.Join(groups), merged);
        }

        return Complete(_values.Summarize(method, merged, repointsFields: false), false, exported);
    }

    private static MemorySummary Complete(
        (ImmutableArray<ThreadVariance> Parameters, ImmutableArray<FieldVariance> Fields, ThreadVariance OtherFields,
            ThreadVariance Unfollowed, ThreadVariance BarrierOnEveryPath) summary, bool repointsFields,
        ImmutableArray<FieldAlias> aliases) =>
        new(summary.Parameters, summary.Fields, summary.OtherFields, summary.Unfollowed, summary.BarrierOnEveryPath,
            repointsFields, aliases);

    // The memories that refer to each other in the flow of the method, from its start (a safe reading of the point
    // where the alias is made): its own aliases (FieldAttachment.Aliases; any memory for one whose value may be any),
    // those its callees make in the structs it passes them by ref or as a receiver, and every field of such a struct
    // or of a struct returned, when the callee does not keep its fields apart. Built on the first event, as it reads
    // the callees' summaries
    private int[][] GetFlowGroups(UniformityValueReader reader)
    {
        if (_flowGroups is { } built)
        {
            return built;
        }

        var groups = ImmutableArray.CreateBuilder<HashSet<int>>();
        foreach (var (assignment, _) in _attachment.Aliases)
        {
            var memories = MemoryResolver.ResolveAlias(_values, _references, assignment, out var all);
            groups.Add(all ? [.. _values.GetAllMemory()] : memories);
        }

        var aliases = ImmutableArray.CreateBuilder<FieldAlias>();
        var structs = ImmutableArray.CreateBuilder<ITypeSymbol>();
        _attachment.AddFlowAliases(reader, aliases, structs);
        AddCalleeGroups(aliases, groups);
        foreach (var type in structs)
        {
            var memories = MemoryResolver.ResolveStructFields(_values, type, out var all);
            groups.Add(all ? [.. _values.GetAllMemory()] : memories);
        }

        _flowGroups = MemoryAliasGroups.Join(groups);
        return _flowGroups;
    }

    // The memories each alias merges: the field it assigns and the memory of the value (FieldAttachment.Aliases), or
    // the memories of the two fields a callee aliased in a struct passed by ref (FieldCheck). An alias in a struct a
    // ref parameter reaches passes on to the caller, as two fields (false when its value is not the memory of a field,
    // or may be any memory)
    private bool TryGetAliasGroups(FieldCheck check, out ImmutableArray<HashSet<int>>.Builder groups,
        out ImmutableArray<FieldAlias> exported)
    {
        groups = ImmutableArray.CreateBuilder<HashSet<int>>();
        var passed = ImmutableArray.CreateBuilder<FieldAlias>();
        passed.AddRange(check.Exported);
        foreach (var (assignment, isExported) in _attachment.Aliases)
        {
            var memories = MemoryResolver.ResolveAlias(_values, _references, assignment, out var all);
            if (all)
            {
                exported = default;
                return false;
            }

            groups.Add(memories);
            if (isExported && !TryExport(assignment, memories, passed))
            {
                exported = default;
                return false;
            }
        }

        AddCalleeGroups(check.Held, groups);
        AddCalleeGroups(check.Exported, groups);
        exported = passed.ToImmutable();
        return true;
    }

    // An alias in a struct a ref parameter reaches, as the field assigned and each field whose memory the value is
    private bool TryExport(ISimpleAssignmentOperation assignment, HashSet<int> memories,
        ImmutableArray<FieldAlias>.Builder passed)
    {
        if (GetName(assignment.Target) is not { } name || !MemoryValues.TryGetFieldKey(name, out var field))
        {
            return false;
        }

        foreach (var memory in memories)
        {
            if (!_values.TryGetFieldKeyOf(memory, out var other))
            {
                return false;
            }

            if (!SymbolEqualityComparer.Default.Equals(field, other) && !passed.Contains(new FieldAlias(field, other)))
            {
                passed.Add(new FieldAlias(field, other));
            }
        }

        return true;
    }

    private void AddCalleeGroups(IReadOnlyList<FieldAlias> aliases,
        ImmutableArray<HashSet<int>>.Builder groups)
    {
        foreach (var alias in aliases)
        {
            var memories = new HashSet<int>();
            _values.AddFieldMemories(alias.Field, memories);
            _values.AddFieldMemories(alias.Other, memories);
            groups.Add(memories);
        }
    }

    private MemoryCallEffect GetCallEffect(IInvocationOperation invocation,
        UniformityValueReader reader, Compilation compilation)
    {
        if (!_callEffects.TryGetValue(invocation, out var effect))
        {
            effect = MemoryCallEffects.GetEffect(invocation, reader, compilation);
            _callEffects.Add(invocation, effect);
        }

        return effect;
    }

    private void AddEvent(int node, UniformityEvent memoryEvent) => recorder.Nodes[node].Events.Add(memoryEvent);
}
