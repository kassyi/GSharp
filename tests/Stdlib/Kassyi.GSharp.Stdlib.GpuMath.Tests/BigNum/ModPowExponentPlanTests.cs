#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Tests of <see cref="ModPowExponentPlan"/>, the host plan of the walk of the NTT ModPow mega kernel over the
/// exponent.
/// </summary>
/// <remarks>
/// The walk of an exponent of bit length L (L &gt;= 1) ends at bit L - 1, its top set bit. The exponent 0 walks nothing
/// (TopWord and TopBit -1, no word; one launch for the state setup and the copy of the result).
/// </remarks>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class ModPowExponentPlanTests
{
    private static (int TopWord, int TopBit, int EffectiveWords, int LaunchCount) Describe(
        in ModPowExponentPlan plan) =>
        (plan.TopWord, plan.TopBit, plan.EffectiveWords, plan.LaunchCount);

    private static uint[] WordsWith(int bufferWords, params (int Index, uint Value)[] set)
    {
        var words = new uint[bufferWords];
        foreach (var (index, value) in set)
        {
            words[index] = value;
        }

        return words;
    }

    // One word: (e, TopWord, TopBit, EffectiveWords, LaunchCount).
    // mutant: ModPowExponentPlan.cs:Create `31 - BitOperations.LeadingZeroCount(exponent[topWord])` ->
    //         `32 - BitOperations.LeadingZeroCount(exponent[topWord])`
    // input: every row with e != 0
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0u, -1, -1, 0, 1)] // e = 0: no word to walk, one launch
    [InlineData(1u, 0, 0, 1, 1)] // bit length 1
    [InlineData(2u, 0, 1, 1, 1)] // bit length 2
    [InlineData(3u, 0, 1, 1, 1)] // bit length 2
    [InlineData(0x80000000u, 0, 31, 1, 1)] // 2^31: bit length 32
    [InlineData(0x80000001u, 0, 31, 1, 1)] // 2^31 + 1: bit length 32
    [InlineData(0xFFFFFFFFu, 0, 31, 1, 1)] // 2^32 - 1: bit length 32
    public void Create_OneWordExponent_PlansTheWalkOfItsTopBit(
        uint exponent, int topWord, int topBit, int effectiveWords, int launchCount)
    {
        var plan = ModPowExponentPlan.Create([exponent]);

        Assert.Equal((topWord, topBit, effectiveWords, launchCount), Describe(plan));
    }

    // 2^32 does not fit in one word: words [0, 1], top word 1, top bit 0, bit length 33.
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_PowerOfTwoThirtyTwo_TopsTheSecondWord()
    {
        var plan = ModPowExponentPlan.Create(WordsWith(2, (1, 1u)));

        Assert.Equal((1, 0, 2, 1), Describe(plan));
    }

    // The zero words above the top word do not change the plan: 3 in 1, 4 and 16 words is bit length 2, one launch of
    // one word.
    // mutant: ModPowExponentPlan.cs:Create `while (topWord >= 0 && exponent[topWord] == 0u)` -> `while (false)`
    //         (the walk covers the buffer width: EffectiveWords 4 and 16, launches 1 and 2)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(16)]
    public void Create_SmallExponentInWiderBuffer_IgnoresTheZeroWordsAbove(int bufferWords)
    {
        var plan = ModPowExponentPlan.Create(WordsWith(bufferWords, (0, 3u)));

        Assert.Equal((0, 1, 1, 1), Describe(plan));
    }

    // The exponent 0 in every width has no word to walk but still plans one launch (the state setup and the copy of
    // the result), and so does an empty buffer.
    // mutant: ModPowExponentPlan.cs:LaunchCount
    //         `Math.Max(1, (int)(((long)EffectiveWords + ChunkWords - 1) / ChunkWords))` ->
    //         `(int)(((long)EffectiveWords + ChunkWords - 1) / ChunkWords)` (the exponent 0 plans no launch)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    public void Create_ZeroExponentInAnyWidth_PlansOneLaunchWithNoWord(int bufferWords)
    {
        var plan = ModPowExponentPlan.Create(WordsWith(bufferWords));

        Assert.Equal((-1, -1, 0, 1), Describe(plan));
    }

    // A bit length of 2^31 or more (a buffer of 2^26 words or more) plans the walk of its top bit, not the exponent 0
    // or a short exponent: 2^31 bits end at bit 2^31 - 1, bit 31 of word 2^26 - 1; 2^32 bits end at bit 2^32 - 1, bit
    // 31 of word 2^27 - 1; 2^32 + 1 bits end at bit 0 of word 2^27. The longest exponent a buffer of int.MaxValue words
    // holds, 2^36 - 32 bits, ends at bit 31 of word int.MaxValue - 1.
    // mutant: ModPowExponentPlan.cs:FromBitLength `if (bitLength <= 0)` -> `if ((int)bitLength <= 0)` (the rows from
    //         2^31 bits on plan the exponent 0)
    // mutant: ModPowExponentPlan.cs:LaunchCount `(int)(((long)EffectiveWords + ChunkWords - 1) / ChunkWords)` ->
    //         `(EffectiveWords + ChunkWords - 1) / ChunkWords` (the last row overflows and plans one launch)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2147483647L, 67108863, 30, 67108864, 8388608)]
    [InlineData(2147483648L, 67108863, 31, 67108864, 8388608)]
    [InlineData(2147483649L, 67108864, 0, 67108865, 8388609)]
    [InlineData(4294967295L, 134217727, 30, 134217728, 16777216)]
    [InlineData(4294967296L, 134217727, 31, 134217728, 16777216)]
    [InlineData(4294967297L, 134217728, 0, 134217729, 16777217)]
    [InlineData(68719476704L, 2147483646, 31, 2147483647, 268435456)]
    public void FromBitLength_BitLengthBeyondInt32_PlansTheTopBit(
        long bitLength, int topWord, int topBit, int effectiveWords, int launchCount)
    {
        var plan = ModPowExponentPlan.FromBitLength(bitLength);

        Assert.Equal((topWord, topBit, effectiveWords, launchCount), Describe(plan));
    }

    // No buffer holds more than int.MaxValue words, so a longer exponent cannot come from the device; a length that
    // would give a top word beyond int is refused instead of planning a wrong word (2^37 would give TopWord -1 and
    // TopBit 31).
    // mutant: ModPowExponentPlan.cs:FromBitLength
    //         `ArgumentOutOfRangeException.ThrowIfGreaterThan(bitLength, MaxBitLength);` -> removed (2^37 plans a top
    //         word of -1)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(68719476705L)]
    [InlineData(68719476736L)]
    [InlineData(137438953472L)]
    [InlineData(long.MaxValue)]
    public void FromBitLength_BitLengthNoBufferHolds_Throws(long bitLength)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ModPowExponentPlan.FromBitLength(bitLength));
    }

    // 2^511 + 1 in 16 words: bit 511 is bit 31 of word 15, bit length 512, 16 words in two launches of 8.
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_PowerOfTwoFiveElevenPlusOneInSixteenWords_PlansTwoLaunches()
    {
        var plan = ModPowExponentPlan.Create(WordsWith(16, (0, 1u), (15, 0x80000000u)));

        Assert.Equal((15, 31, 16, 2), Describe(plan));
    }

    // A top word at index 7 is the last word of the first chunk: 8 words, one launch; bit length 7 * 32 + 1 = 225.
    // At index 8 it starts the second chunk: 9 words, two launches; bit length 8 * 32 + 1 = 257.
    // mutant: ModPowExponentPlan.cs:LaunchCount `((long)EffectiveWords + ChunkWords - 1) / ChunkWords` ->
    //         `(long)EffectiveWords / ChunkWords + 1` (index 7 plans two launches)
    // mutant: ModPowExponentPlan.cs:EffectiveWords `TopWord + 1` -> `TopWord` (index 7 plans 7 words)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(7, 8, 1)]
    [InlineData(8, 9, 2)]
    public void Create_TopWordAtTheChunkBoundary_CountsTheLaunchesOfTheChunks(
        int topWord, int effectiveWords, int launchCount)
    {
        var plan = ModPowExponentPlan.Create(WordsWith(16, (topWord, 1u)));

        Assert.Equal((topWord, 0, effectiveWords, launchCount), Describe(plan));
    }

    // All 256 bits set, in 8 words and in a 16-word buffer: top word 7, top bit 31, bit length 256, one launch.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(8)]
    [InlineData(16)]
    public void Create_AllOnesTwoHundredFiftySixBits_PlansOneLaunchOfEightWords(int bufferWords)
    {
        var plan = ModPowExponentPlan.Create(
            WordsWith(bufferWords, [.. Enumerable.Range(0, 8).Select(static i => (i, 0xFFFFFFFFu))]));

        Assert.Equal((7, 31, 8, 1), Describe(plan));
    }

    // Top bit 31 of the second word: bit length = topWord * 32 + topBit + 1 = 1 * 32 + 31 + 1 = 64.
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_TopBitThirtyOneOfTheSecondWord_TopsTheSecondWord()
    {
        var plan = ModPowExponentPlan.Create(WordsWith(2, (0, 1u), (1, 0x80000000u)));

        Assert.Equal((1, 31, 2, 1), Describe(plan));
    }

    // The plan from the bit length alone agrees with the plan from the words for the exponent 2^(L - 1), whose bit
    // length is L. Bit length 0 is the exponent 0 (TopBit -1, one launch). L = 33 is top word 1, top bit 0 (index
    // 32); L = 256 and 257 straddle the 8-word launch boundary (LaunchCount 1 and 2).
    // mutant: ModPowExponentPlan.cs FromBitLength `var topIndex = bitLength - 1;` -> `var topIndex = bitLength;`
    // mutant: ModPowExponentPlan.cs FromBitLength `(int)(topIndex % 32)` -> `(int)(topIndex % 31)`
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(512)]
    public void FromBitLength_PowerOfTwoExponent_AgreesWithCreate(int bitLength)
    {
        var words = new uint[17];
        if (bitLength > 0)
        {
            words[(bitLength - 1) / 32] = 1u << ((bitLength - 1) % 32);
        }

        var fromWords = ModPowExponentPlan.Create(words);
        var fromBitLength = ModPowExponentPlan.FromBitLength(bitLength);

        Assert.Equal(Describe(fromWords), Describe(fromBitLength));
    }

    // 288 bits: top index 287 = 8 * 32 + 31, so top word 8 and top bit 31; 9 words need 2 launches of 8.
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FromBitLength_TwoHundredEightyEightBits_PlansNineWordsInTwoLaunches()
    {
        var plan = ModPowExponentPlan.FromBitLength(288);

        Assert.Equal((8, 31, 9, 2), Describe(plan));
    }
}
