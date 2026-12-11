using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum;

/// <summary>
/// One level of the precision-doubling ladder of the inverse square root: the sizes and shifts that the level
/// <c>p</c> needs, all derived from the operand words <c>h</c> and the margin words <c>m</c> by
/// <see cref="InverseSqrtLadderSchedule.Build"/>.
/// </summary>
/// <remarks>
/// The operand <c>X</c> has <c>h</c> words with <c>2^(32h-2) &lt;= X &lt; 2^(32h)</c>. A level of <c>p</c> words takes
/// <c>Y_q</c> of the level below (<c>q</c> words) to <c>Y'</c> of <c>p</c> words, both scaled by
/// <c>Y*(p) = 2^(16h - 2 + 32p) / sqrt(X)</c>:
/// <list type="bullet">
///   <item><description><c>S = floor(Y_q^2 / 2^(32 * SFirstWord))</c>, the words <c>SFirstWord .. 2q</c> of the
///   square;</description></item>
///   <item><description><c>A_k</c> = the <see cref="AWords"/> words of <c>X</c> from word <see cref="AFirstWord"/>
///   up;</description></item>
///   <item><description><c>R = 2^OneBit - A_k * S</c>, never negative;</description></item>
///   <item><description><c>D = floor(R / 2^DShiftBits)</c>, which fits <see cref="Dw"/> words with 22 bits to
///   spare;</description></item>
///   <item><description><c>dY = floor(Y_q * D / 2^DyShiftBits)</c>;</description></item>
///   <item><description><c>Y' = Y_q * 2^(32 (p - q)) + dY - 1</c>.</description></item>
/// </list>
/// </remarks>
/// <param name="P">The words <c>p</c> of the level.</param>
/// <param name="Q">The words <c>q</c> of the level below that supplies <c>Y_q</c>: <c>floor(p / 2) + 1</c>, and 2 for
/// the first level, which starts from the initial guess.</param>
/// <param name="Dw">The words <c>dw = max(2, ceil(p / 2))</c> of <c>D</c>.</param>
/// <param name="AWords">The words <c>a = min(p + 1, h)</c> of <c>A_k</c>.</param>
/// <param name="AFirstWord">The index <c>h - a</c> of the first word of <c>X</c> that <c>A_k</c> takes.</param>
/// <param name="SFirstWord">The index <c>2q - p - 1</c> (0 or 1 for <c>p &gt;= 3</c>) of the first word of the square
/// <c>Y_q^2</c> that <c>S</c> takes, which makes <c>S</c> exactly <c>p + 1</c> words.</param>
/// <param name="Length">The transform length of the level: the smallest power of two, at least 2, that holds the
/// <c>p + 1 + a</c> words of the product <c>A_k * S</c>.</param>
/// <param name="TwiddleShift">The base-2 logarithm of the transform length of the last level over
/// <paramref name="Length"/>: the shift of every twiddle index when the twiddle table of the last level serves this
/// level.</param>
/// <param name="OneBit">The bit <c>32 (p + a) + 28</c> of the constant that <c>A_k * S</c> is subtracted from: the
/// <c>2^(64p + 60)</c> of the derivation, scaled down by the zero words that <c>A_k</c> lacks when <c>h &lt;
/// p + 1</c>.</param>
/// <param name="DShiftBits">The shift <c>32 a + 28</c> that turns <c>R</c> into <c>D</c>.</param>
/// <param name="DyShiftBits">The shift <c>32 q + 1</c> that turns <c>Y_q * D</c> into <c>dY</c>.</param>
internal readonly record struct InverseSqrtLadderLevel(
    int P,
    int Q,
    int Dw,
    int AWords,
    int AFirstWord,
    int SFirstWord,
    int Length,
    int TwiddleShift,
    int OneBit,
    int DShiftBits,
    int DyShiftBits);

/// <summary>
/// The levels of the precision-doubling ladder of the inverse square root for an operand of <c>h</c> words and
/// <c>m</c> margin words, first level first, with the shift that turns the last level into the result.
/// </summary>
internal sealed class InverseSqrtLadderSchedule
{
    private readonly InverseSqrtLadderLevel[] _levels;

    private InverseSqrtLadderSchedule(InverseSqrtLadderLevel[] levels, int outShift)
    {
        _levels = levels;
        OutShift = outShift;
    }

    /// <summary>The levels, first level (2 words) first, last level <c>p_F</c> words last.</summary>
    public ReadOnlySpan<InverseSqrtLadderLevel> Levels => _levels;

    /// <summary>The number of levels.</summary>
    public int LevelCount => _levels.Length;

    /// <summary>
    /// The shift <c>s = 32 p_F - 16 h - 32 m - 2</c> of the last level: the result is
    /// <c>x = floor(Y_F / 2^s)</c>. It is 30 for an even <c>h</c> and 14 for an odd one, more when the last level is
    /// widened to 3 words.
    /// </summary>
    public int OutShift { get; }

    /// <summary>
    /// Builds the levels for an operand of <paramref name="operandWords"/> words (<c>h</c>) and
    /// <paramref name="marginWords"/> margin words (<c>m</c>): the last level has
    /// <c>p_F = max(3, floor(h / 2) + m + 1)</c> words, each level below has <c>q = floor(p / 2) + 1</c> words down to
    /// 3, and the first has 2.
    /// </summary>
    /// <remarks>
    /// <c>q = floor(p / 2) + 1</c> is the smallest choice that keeps <c>64 q &gt;= 32 p + 32</c> and
    /// <c>p - q &lt;= dw - 1</c>, which the bound <c>D &lt; 2^(32 dw - 22)</c> needs; <c>ceil(p / 2)</c> is one word
    /// too few for an even <c>p</c>.
    /// </remarks>
    /// <param name="operandWords">The words <c>h</c> of the operand, at least 1.</param>
    /// <param name="marginWords">The margin words <c>m</c>, not negative.</param>
    /// <returns>The schedule.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="operandWords"/> is below 1 or
    /// <paramref name="marginWords"/> is negative.</exception>
    /// <exception cref="ArgumentException">The product <c>A_k * S</c> of the last level, <c>p_F + 1 + min(p_F + 1,
    /// h)</c> words, has more than <see cref="CooperativeMegaKernelLauncher.MaxProductWords"/> words. The parameter
    /// name is <paramref name="marginWords"/> when it is larger than <paramref name="operandWords"/>, else
    /// <paramref name="operandWords"/>.</exception>
    public static InverseSqrtLadderSchedule Build(int operandWords, int marginWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(operandWords, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(marginWords);

        // The widest product is A_k * S of the last level, p_F + 1 + min(p_F + 1, h) words; a mega-kernel transforms at
        // most MaxProductWords. Computed as long: p_F alone can approach int.MaxValue.
        var lastWordsWide = Math.Max(3L, operandWords / 2 + (long)marginWords + 1);
        var productWords = lastWordsWide + 1 + Math.Min(lastWordsWide + 1, operandWords);
        if (productWords > CooperativeMegaKernelLauncher.MaxProductWords)
        {
            throw new ArgumentException(
                $"The ladder of {operandWords} operand words and {marginWords} margin words has a product of "
                + $"{productWords} words, more than the {CooperativeMegaKernelLauncher.MaxProductWords} words of the "
                + "widest mega-kernel product.",
                marginWords > operandWords ? nameof(marginWords) : nameof(operandWords));
        }

        var lastWords = (int)lastWordsWide;

        // The words of each level, last level first; at most 33 for any int
        Span<int> words = stackalloc int[40];
        var count = 0;
        for (var p = lastWords; ; p = p / 2 + 1)
        {
            words[count++] = p;
            if (p == 2)
            {
                break;
            }
        }

        var lastLength = ProductLength(lastWords, operandWords);
        var levels = new InverseSqrtLadderLevel[count];
        for (var i = 0; i < count; i++)
        {
            var q = i == 0 ? 2 : levels[i - 1].P;
            levels[i] = CreateLevel(words[count - 1 - i], q, operandWords, lastLength);
        }

        ThrowIfLengthsDecrease(levels);
        return new InverseSqrtLadderSchedule(levels, 32 * lastWords - 16 * operandWords - 32 * marginWords - 2);
    }

    /// <summary>
    /// Throws when the transform length of a level is below the one of the level before it: the launcher splits the
    /// levels at the first one above a length, which is a split of the ladder only when the lengths never decrease.
    /// </summary>
    /// <param name="levels">The levels, first level first.</param>
    /// <exception cref="InvalidOperationException">A level has a shorter transform than the level before it.
    /// </exception>
    internal static void ThrowIfLengthsDecrease(ReadOnlySpan<InverseSqrtLadderLevel> levels)
    {
        for (var i = 1; i < levels.Length; i++)
        {
            if (levels[i].Length < levels[i - 1].Length)
            {
                throw new InvalidOperationException(
                    $"The transform length of ladder level {i} ({levels[i].Length}) is below the one before it "
                    + $"({levels[i - 1].Length}).");
            }
        }
    }

    // The row of the level of p words that takes Y_q of q words, in a ladder whose last level transforms lastLength
    private static InverseSqrtLadderLevel CreateLevel(int p, int q, int operandWords, int lastLength)
    {
        var a = Math.Min(p + 1, operandWords);
        var length = ProductLength(p, operandWords);
        return new InverseSqrtLadderLevel(
            P: p,
            Q: q,
            Dw: Math.Max(2, p - p / 2),
            AWords: a,
            AFirstWord: operandWords - a,
            SFirstWord: 2 * q - p - 1,
            Length: length,
            TwiddleShift: int.Log2(lastLength / length),
            OneBit: 32 * (p + a) + 28,
            DShiftBits: 32 * a + 28,
            DyShiftBits: 32 * q + 1);
    }

    // The transform length for the product A_k * S of a level of p words: p + 1 + min(p + 1, h) words
    private static int ProductLength(int p, int operandWords) =>
        CooperativeMegaKernelLauncher.TransformLengthFor32(p + 1 + Math.Min(p + 1, operandWords));
}
