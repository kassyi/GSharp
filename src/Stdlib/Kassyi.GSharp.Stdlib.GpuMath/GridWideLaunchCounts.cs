namespace Kassyi.GSharp.Stdlib.GpuMath;

/// <summary>
/// Counts the launches of one operation by the path that ran them, one block or the whole grid, which the tests read
/// to see which path ran.
/// </summary>
internal sealed class GridWideLaunchCounts
{
    private int _singleBlockRuns;
    private int _gridWideRuns;
    private int _lastTileCount;

    /// <summary>Gets the number of launches that ran in one block.</summary>
    internal int SingleBlockRuns => Volatile.Read(ref _singleBlockRuns);

    /// <summary>Gets the number of launches that ran as two passes over the whole grid.</summary>
    internal int GridWideRuns => Volatile.Read(ref _gridWideRuns);

    /// <summary>Gets the tile count (the grid size of the first pass) of the latest grid-wide launch.</summary>
    internal int LastTileCount => Volatile.Read(ref _lastTileCount);

    /// <summary>Counts a launch that runs in one block.</summary>
    internal void CountSingleBlock() => Interlocked.Increment(ref _singleBlockRuns);

    /// <summary>Counts a grid-wide launch of <paramref name="tileCount"/> tiles.</summary>
    internal void CountGridWide(int tileCount)
    {
        Volatile.Write(ref _lastTileCount, tileCount);
        Interlocked.Increment(ref _gridWideRuns);
    }
}
