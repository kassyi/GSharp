using System.Numerics;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The part of an exponent that the NTT ModPow mega kernel walks: which word and bit are the top set bit, and how
/// many launches of <see cref="ChunkWords"/> words cover the walk.
/// </summary>
/// <remarks>
/// The walk goes from bit 0 up to the top set bit; the zero words above it are not visited. The exponent 0 has no
/// word to walk (TopWord and TopBit are -1) but still plans one launch (it initializes the state and copies the
/// result out): the result is <c>1 mod m</c>.
/// </remarks>
internal readonly struct ModPowExponentPlan
{
    /// <summary>The number of exponent words one kernel launch walks.</summary>
    internal const int ChunkWords = 8;

    private ModPowExponentPlan(int topWord, int topBit)
    {
        TopWord = topWord;
        TopBit = topBit;
    }

    /// <summary>The index of the highest non-zero word; -1 for the exponent 0.</summary>
    public int TopWord { get; }

    /// <summary>
    /// The index (0 to 31) of the highest set bit within <see cref="TopWord"/>; -1 for the exponent 0.
    /// </summary>
    public int TopBit { get; }

    /// <summary>The number of words the walk covers, <see cref="TopWord"/> + 1 (0 for the exponent 0).</summary>
    public int EffectiveWords => TopWord + 1;

    /// <summary>The number of kernel launches that cover <see cref="EffectiveWords"/> words (at least 1).</summary>
    public int LaunchCount => Math.Max(1, (int)(((long)EffectiveWords + ChunkWords - 1) / ChunkWords));

    /// <summary>The largest bit length of an exponent: a buffer of <see cref="int.MaxValue"/> words.</summary>
    internal const long MaxBitLength = (long)int.MaxValue * 32;

    /// <summary>
    /// Plans the walk over an exponent with <paramref name="bitLength"/> significant bits (0 for the exponent 0).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="bitLength"/> is more than <see cref="MaxBitLength"/>: no buffer holds that many bits, and its
    /// top word would not be an index.
    /// </exception>
    public static ModPowExponentPlan FromBitLength(long bitLength)
    {
        if (bitLength <= 0)
        {
            return new ModPowExponentPlan(topWord: -1, topBit: -1);
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(bitLength, MaxBitLength);

        var topIndex = bitLength - 1;
        return new ModPowExponentPlan((int)(topIndex / 32), (int)(topIndex % 32));
    }

    /// <summary>
    /// Plans the walk over <paramref name="exponent"/>, the exponent words with the lowest word first.
    /// </summary>
    public static ModPowExponentPlan Create(ReadOnlySpan<uint> exponent)
    {
        var topWord = exponent.Length - 1;
        while (topWord >= 0 && exponent[topWord] == 0u)
        {
            topWord--;
        }

        if (topWord < 0)
        {
            return new ModPowExponentPlan(topWord: -1, topBit: -1);
        }

        return new ModPowExponentPlan(topWord, topBit: 31 - BitOperations.LeadingZeroCount(exponent[topWord]));
    }
}
