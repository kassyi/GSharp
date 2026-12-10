namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// What <see cref="MemoryUniformity.Summarize"/> gives a device function's summary (<see cref="CalleeVariance"/>).
/// </summary>
/// <param name="Parameters">The memory of each parameter where it returns.</param>
/// <param name="Fields">The memory of each field it names.</param>
/// <param name="OtherFields">The memory of any other field.</param>
/// <param name="Unfollowed">What a write the analysis does not follow left.</param>
/// <param name="BarrierOnEveryPath">The barrier that every path to its return passes.</param>
/// <param name="RepointsFields">Whether every field gets the memory of all of them.</param>
/// <param name="Aliases">The aliases it passes on to its caller.</param>
internal readonly record struct MemorySummary(
    ImmutableArray<ThreadVariance> Parameters,
    ImmutableArray<FieldVariance> Fields,
    ThreadVariance OtherFields,
    ThreadVariance Unfollowed,
    ThreadVariance BarrierOnEveryPath,
    bool RepointsFields,
    ImmutableArray<FieldAlias> Aliases);
