using System.Numerics;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The part of an exponent that the NTT ModPow mega kernel walks, and what that walk costs: which word and bit
/// are the top set bit, how many launches of <see cref="ChunkWords"/> words cover the walk, and how many squarings
/// and multiplies it performs.
/// </summary>
/// <remarks>
/// The walk goes from bit 0 up to the top set bit; the zero words above it are not visited. The exponent 0 still
/// plans one launch (it initializes the state and copies the result out) with an empty walk: the result is
/// <c>1 mod m</c>.
/// </remarks>
internal readonly struct ModPowExponentPlan
{
    /// <summary>The number of exponent words one kernel launch walks.</summary>
    internal const int ChunkWords = 8;

    private ModPowExponentPlan(int topWord, int topBit, long squarings, long multiplies)
    {
        TopWord = topWord;
        TopBit = topBit;
        Squarings = squarings;
        Multiplies = multiplies;
    }

    /// <summary>The index of the highest non-zero word; 0 for the exponent 0.</summary>
    public int TopWord { get; }

    /// <summary>The index (0 to 31) of the highest set bit within <see cref="TopWord"/>; -1 for the exponent 0.</summary>
    public int TopBit { get; }

    /// <summary>The number of words the walk covers, <see cref="TopWord"/> + 1 (1 for the exponent 0).</summary>
    public int EffectiveWords => TopWord + 1;

    /// <summary>The number of kernel launches that cover <see cref="EffectiveWords"/> words (at least 1).</summary>
    public int LaunchCount => (EffectiveWords + ChunkWords - 1) / ChunkWords;

    /// <summary>The squarings the walk performs: the bit length of the exponent minus 1; 0 for the exponent 0.</summary>
    public long Squarings { get; }

    /// <summary>
    /// The multiplies the walk performs: the number of set bits of the exponent; -1 when the plan comes from the bit
    /// length alone (<see cref="FromBitLength"/>), which does not give the number of set bits.
    /// </summary>
    public long Multiplies { get; }

    /// <summary>Plans the walk over an exponent with <paramref name="bitLength"/> significant bits (0 for the exponent 0).</summary>
    public static ModPowExponentPlan FromBitLength(long bitLength)
    {
        if (bitLength <= 0)
        {
            return new ModPowExponentPlan(topWord: 0, topBit: -1, squarings: 0, multiplies: 0);
        }

        var topIndex = bitLength - 1;
        return new ModPowExponentPlan((int)(topIndex / 32), (int)(topIndex % 32), squarings: topIndex, multiplies: -1);
    }

    /// <summary>Plans the walk over <paramref name="exponent"/>, the exponent words with the lowest word first.</summary>
    public static ModPowExponentPlan Create(ReadOnlySpan<uint> exponent)
    {
        var topWord = exponent.Length - 1;
        while (topWord >= 0 && exponent[topWord] == 0u)
        {
            topWord--;
        }

        if (topWord < 0)
        {
            return new ModPowExponentPlan(topWord: 0, topBit: -1, squarings: 0, multiplies: 0);
        }

        var topBit = 31 - BitOperations.LeadingZeroCount(exponent[topWord]);
        long multiplies = 0;
        for (var i = 0; i <= topWord; i++)
        {
            multiplies += BitOperations.PopCount(exponent[i]);
        }

        // Words * 32 can exceed the range of int for a long exponent buffer.
        var bitLength = topWord * 32L + topBit + 1;
        return new ModPowExponentPlan(topWord, topBit, squarings: bitLength - 1, multiplies);
    }
}
