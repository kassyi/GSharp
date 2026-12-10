namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Classifies the synchronization intrinsics of <c>Kassyi.GSharp.Core</c> (<c>Gpu</c>, <c>Warp</c>, <c>Wmma</c>) and
/// <see cref="System.Threading.Interlocked"/> by symbol, so that the analyzers, the uniformity analysis and the
/// lowering share one definition of which calls are barriers, which split the state machine and which return
/// thread-variant values.
/// </summary>
/// <remarks>
/// [WHY] A call is recognized by its symbol, never by how it is spelled: a <c>using</c> alias, <c>using static</c> or a
/// fully qualified name reaches the same method, and a user's own type named <c>Gpu</c> or <c>Interlocked</c> does not
/// (#503, #1072). Members are matched by their exact names; all overloads of a name share its classification (whether
/// <c>Gpu.SyncGrid</c> has a body is <see cref="GpuMacroClassifier"/>'s question). <c>SyncIntrinsicClassifierTests</c>
/// compares the table with every public static method of the types, so a new intrinsic is classified when it is added.
/// </remarks>
internal static class SyncIntrinsicClassifier
{
    private static readonly SyncIntrinsicInfo s_variantValue =
        new(SyncIntrinsicKind.None, SyncScope.None, splitsStateMachine: false, resultIsThreadVariant: true);

    private static readonly SyncIntrinsicInfo s_warpCollective =
        new(SyncIntrinsicKind.WarpCollective, SyncScope.Warp, splitsStateMachine: false, resultIsThreadVariant: true);

    /// <summary>
    /// Classifies <paramref name="method"/>; any method that is not a member of the Core <c>Gpu</c>, <c>Warp</c> or
    /// <c>Wmma</c> type or <see cref="System.Threading.Interlocked"/> is <see langword="default"/>.
    /// </summary>
    public static SyncIntrinsicInfo Classify(IMethodSymbol method)
    {
        // Only the members of the top-level Core types and System.Threading.Interlocked are classified: not those of a
        // nested type (Gpu.Hint), nor of a user's own type of the same name
        if (method.ContainingType is not { ContainingType: null } type)
        {
            return default;
        }

        if (type.Name == TypeConstants.InterlockedType && type.ContainingNamespace.IsSystemThreading())
        {
            return ClassifyInterlockedMember(method.Name);
        }

        if (!type.ContainingNamespace.IsCoreNamespace())
        {
            return default;
        }

        return type.Name switch
        {
            TypeConstants.GpuType => ClassifyGpuMember(method.Name),
            TypeConstants.WarpType => ClassifyWarpMember(method.Name),
            // Every lane of the warp takes part in each WMMA operation
            TypeConstants.WmmaType => s_warpCollective,
            _ => default
        };
    }

    /// <summary>
    /// Whether <paramref name="method"/> is a member of <see cref="System.Threading.Interlocked"/>,
    /// <see cref="System.Threading.Volatile"/> or <see cref="System.Threading.Thread"/> (<c>Thread.MemoryBarrier</c>).
    /// </summary>
    public static bool IsThreadingMember(IMethodSymbol method) =>
        method.ContainingType is { Name: TypeConstants.InterlockedType or "Volatile" or "Thread", ContainingType: null } type &&
        type.ContainingNamespace.IsSystemThreading();

    /// <summary>Whether <paramref name="method"/> is <c>Warp.ActiveMask()</c> of <c>Kassyi.GSharp.Core</c>.</summary>
    public static bool IsWarpActiveMask(IMethodSymbol method) =>
        method is { Name: TypeConstants.ActiveMaskMethod, ContainingType: { Name: TypeConstants.WarpType, ContainingType: null } type } &&
        type.ContainingNamespace.IsCoreNamespace();

    /// <summary>Whether reading <paramref name="symbol"/> gives a value that may differ between the threads of a block (<c>ThreadIndex.X</c>, <c>.Y</c>, <c>.Z</c>).</summary>
    public static bool IsThreadVariantSource(ISymbol symbol) =>
        symbol is IPropertySymbol { ContainingType: { Name: TypeConstants.ThreadIndexType, ContainingType: null } type } &&
        type.ContainingNamespace.IsCoreNamespace();

    /// <summary>
    /// Whether reading <paramref name="symbol"/> gives a value that is the same in every thread of a block but may differ
    /// between the blocks of the grid (<c>BlockIndex.X</c>, <c>.Y</c>, <c>.Z</c>).
    /// </summary>
    public static bool IsBlockVariantSource(ISymbol symbol) =>
        symbol is IPropertySymbol { ContainingType: { Name: TypeConstants.BlockIndexType, ContainingType: null } type } &&
        type.ContainingNamespace.IsCoreNamespace();

    private static SyncIntrinsicInfo ClassifyGpuMember(string name) => name switch
    {
        TypeConstants.SyncThreadsMethod =>
            new SyncIntrinsicInfo(SyncIntrinsicKind.BlockBarrier, SyncScope.Block, splitsStateMachine: true,
                resultIsThreadVariant: false),
        TypeConstants.GpuMacros.SyncGrid =>
            new SyncIntrinsicInfo(SyncIntrinsicKind.GridBarrier, SyncScope.Grid, splitsStateMachine: true,
                resultIsThreadVariant: false),
        "SyncWarp" =>
            new SyncIntrinsicInfo(SyncIntrinsicKind.WarpShuffle, SyncScope.Warp, splitsStateMachine: true,
                resultIsThreadVariant: false, WarpShuffleKind.SyncWarp),
        "MatchAnySync" => Shuffle(WarpShuffleKind.MatchAny),
        "MatchAllSync" => Shuffle(WarpShuffleKind.MatchAll),
        "ThreadFence" or "ThreadFenceBlock" or "ThreadFenceSystem" =>
            new SyncIntrinsicInfo(SyncIntrinsicKind.MemoryFence, SyncScope.None, splitsStateMachine: false,
                resultIsThreadVariant: false),
        "MBarrierInit" or "MBarrierArrive" or "MBarrierWait" =>
            new SyncIntrinsicInfo(SyncIntrinsicKind.AsyncBarrier, SyncScope.None, splitsStateMachine: false,
                resultIsThreadVariant: false),
        "LaneId" or "WarpId" or "SmId" or "Clock" or "Clock64" => s_variantValue,
        "AtomicAdd" or "AtomicSub" or "AtomicExch" or "AtomicMin" or "AtomicMax" or "AtomicInc" or "AtomicDec"
            or "AtomicCAS" or "AtomicAnd" or "AtomicOr" or "AtomicXor" => s_variantValue,
        _ => default
    };

    private static SyncIntrinsicInfo ClassifyWarpMember(string name) => name switch
    {
        "ShuffleSync" => Shuffle(WarpShuffleKind.Sync),
        "ShuffleDownSync" => Shuffle(WarpShuffleKind.Down),
        "ShuffleUpSync" => Shuffle(WarpShuffleKind.Up),
        "ShuffleXorSync" => Shuffle(WarpShuffleKind.Xor),
        "BallotSync" => Shuffle(WarpShuffleKind.Ballot),
        "AllSync" => Shuffle(WarpShuffleKind.All),
        "AnySync" => Shuffle(WarpShuffleKind.Any),
        "ReduceAddSync" => Shuffle(WarpShuffleKind.ReduceAdd),
        "ReduceMinSync" => Shuffle(WarpShuffleKind.ReduceMin),
        "ReduceMaxSync" => Shuffle(WarpShuffleKind.ReduceMax),
        "ReduceAndSync" => Shuffle(WarpShuffleKind.ReduceAnd),
        "ReduceOrSync" => Shuffle(WarpShuffleKind.ReduceOr),
        "ReduceXorSync" => Shuffle(WarpShuffleKind.ReduceXor),
        TypeConstants.ActiveMaskMethod => Shuffle(WarpShuffleKind.ActiveMask),
        _ => default
    };

    private static SyncIntrinsicInfo ClassifyInterlockedMember(string name) => name switch
    {
        "Add" or "Exchange" or "CompareExchange" or "Increment" or "Decrement" or "And" or "Or" or "Read" =>
            s_variantValue,
        "MemoryBarrier" or "MemoryBarrierProcessWide" =>
            new SyncIntrinsicInfo(SyncIntrinsicKind.MemoryFence, SyncScope.None, splitsStateMachine: false,
                resultIsThreadVariant: false),
        _ => default
    };

    private static SyncIntrinsicInfo Shuffle(WarpShuffleKind shuffle) =>
        new(SyncIntrinsicKind.WarpShuffle, SyncScope.Warp, splitsStateMachine: true, resultIsThreadVariant: true,
            shuffle);
}
