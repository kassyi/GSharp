namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum;

/// <summary>
/// When the carry chain of an addition or subtraction runs as two passes over the whole grid instead of one block.
/// </summary>
/// <remarks>
/// A carry chain of <c>n</c> words goes through a single block in chunks of its size, one after another. Above
/// <see cref="DefaultMinWords"/> words the chain is cut into tiles of <see cref="DefaultTileWords"/> words, one block
/// each, and the carry between tiles is resolved by a second pass.
/// </remarks>
internal static class GridWideAddSubtract
{
    /// <summary>The word count above which the two passes replace the one-block kernel.</summary>
    internal const int DefaultMinWords = 28672;

    /// <summary>The words of one tile, a multiple of 32.</summary>
    internal const int DefaultTileWords = 8192;

    /// <summary>The widest tile <see cref="TileWordsOverride"/> accepts.</summary>
    internal const int MaxTileWords = 1 << 20;

    private static readonly AsyncLocal<int?> s_minWordsOverride = new();
    private static readonly AsyncLocal<int?> s_tileWordsOverride = new();

    /// <summary>
    /// Gets or sets the word count above which the two passes run, for the current execution context; used by tests
    /// and benchmarks to run them on small operands. <see langword="null"/> selects <see cref="DefaultMinWords"/>.
    /// </summary>
    internal static int? MinWordsOverride
    {
        get => s_minWordsOverride.Value;
        set => s_minWordsOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the words of one tile (a multiple of 32, at most <see cref="MaxTileWords"/>), for the current
    /// execution context; used by tests and benchmarks. <see langword="null"/> selects <see cref="DefaultTileWords"/>.
    /// </summary>
    internal static int? TileWordsOverride
    {
        get => s_tileWordsOverride.Value;
        set
        {
            if (value is { } words && (words <= 0 || words % 32 != 0 || words > MaxTileWords))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value), value, "A tile is a positive multiple of 32 words, at most MaxTileWords.");
            }

            s_tileWordsOverride.Value = value;
        }
    }

    /// <summary>Whether a carry chain over <paramref name="words"/> words runs as two passes.</summary>
    internal static bool Applies(int words) => words > (MinWordsOverride ?? DefaultMinWords);

    /// <summary>The tile count of a carry chain over <paramref name="words"/> words.</summary>
    internal static int TileCount(int words)
    {
        var tileWords = TileWordsOverride ?? DefaultTileWords;
        return (int)(((long)words + tileWords - 1) / tileWords);
    }

    /// <summary>
    /// Queues the two passes of <c>result = a + b</c> or <c>a - b</c> (<see cref="BigIntWideOps"/>.AddSubtract)
    /// over <paramref name="words"/> words on the stream of the workspace. The kernel flags are the
    /// <c>subtract</c> argument of <see cref="GpuBigIntWideKernels.AddSubWideKernel"/>.
    /// </summary>
    internal static void AddSubtract(GpuWorkspace workspace, GpuBigUInt a, GpuBigUInt b, GpuBigUInt result, int words,
        int kernelFlags)
    {
        var tileWords = TileWordsOverride ?? DefaultTileWords;
        var tileCount = TileCount(words);
        var blockDim = (uint)Math.Min(1024, tileWords);

        // The first pass writes every summary, so the buffer needs no clearing
        using var summary = workspace.RentTemp(tileCount);
        GpuBigIntWideKernels.LaunchAddSubWideTileKernelPtr(
            a.ToProxy(), a.NumWords, b.ToProxy(), b.NumWords, result.ToProxy(), result.NumWords, words, kernelFlags,
            tileWords, summary.ToProxy(), gridDimX: (uint)tileCount, blockDimX: blockDim, hStream: workspace.Stream);
        GpuBigIntWideKernels.LaunchAddSubWideCarryKernelPtr(
            result.ToProxy(), result.NumWords, words, kernelFlags, tileWords, tileCount, summary.ToProxy(),
            workspace.CorrectionStatusProxy, gridDimX: (uint)tileCount, blockDimX: blockDim, hStream: workspace.Stream);
        workspace.AddSubtractLaunches.CountGridWide(tileCount);
    }

    /// <summary>
    /// Queues the two passes of <c>result = a - scalar</c> (the scalar kernel contract: words above the difference
    /// are cleared, a difference below zero is reported) on the stream of the workspace.
    /// </summary>
    internal static void SubtractScalar(GpuWorkspace workspace, GpuBigUInt a, uint scalar, GpuBigUInt result)
    {
        var tileWords = TileWordsOverride ?? DefaultTileWords;
        var tileCount = TileCount(a.NumWords);
        var blockDim = (uint)Math.Min(1024, tileWords);

        using var summary = workspace.RentTemp(tileCount);
        GpuBigIntScalarKernels.LaunchScalarSubTileKernelPtr(
            a.ToProxy(), scalar, result.ToProxy(), a.NumWords, tileWords, summary.ToProxy(),
            gridDimX: (uint)tileCount, blockDimX: blockDim, hStream: workspace.Stream);
        GpuBigIntScalarKernels.LaunchScalarSubCarryKernelPtr(
            result.ToProxy(), a.NumWords, result.NumWords, tileWords, tileCount, summary.ToProxy(),
            workspace.CorrectionStatusProxy, gridDimX: (uint)tileCount, blockDimX: blockDim, hStream: workspace.Stream);
        workspace.ScalarSubtractLaunches.CountGridWide(tileCount);
    }
}
