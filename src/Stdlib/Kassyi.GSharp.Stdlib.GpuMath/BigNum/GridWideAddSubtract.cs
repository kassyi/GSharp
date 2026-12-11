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
    internal const int DefaultMinWords = 16384;

    /// <summary>The words of one tile, a multiple of 32.</summary>
    internal const int DefaultTileWords = 8192;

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
    /// Gets or sets the words of one tile (a multiple of 32), for the current execution context; used by tests and
    /// benchmarks. <see langword="null"/> selects <see cref="DefaultTileWords"/>.
    /// </summary>
    internal static int? TileWordsOverride
    {
        get => s_tileWordsOverride.Value;
        set
        {
            if (value is <= 0 || value % 32 != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A tile is a positive multiple of 32 words.");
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
        return (words + tileWords - 1) / tileWords;
    }
}
