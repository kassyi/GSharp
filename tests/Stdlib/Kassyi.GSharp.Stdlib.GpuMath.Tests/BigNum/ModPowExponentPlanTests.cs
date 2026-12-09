#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Tests of <see cref="ModPowExponentPlan"/>, the host plan of the walk of the NTT ModPow mega kernel over the exponent.
/// </summary>
/// <remarks>
/// A walk over an exponent of bit length L (L &gt;= 1) has L - 1 squarings and popcount(e) multiplies: bit L - 1 is
/// the top set bit and the squaring after it is skipped. The exponent 0 walks nothing (TopBit -1, one launch for the
/// state setup and the copy of the result).
/// </remarks>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class ModPowExponentPlanTests
{
    private static (int TopWord, int TopBit, int EffectiveWords, int LaunchCount, long Squarings, long Multiplies)
        Describe(in ModPowExponentPlan plan) =>
        (plan.TopWord, plan.TopBit, plan.EffectiveWords, plan.LaunchCount, plan.Squarings, plan.Multiplies);

    private static uint[] WordsWith(int bufferWords, params (int Index, uint Value)[] set)
    {
        var words = new uint[bufferWords];
        foreach (var (index, value) in set)
        {
            words[index] = value;
        }

        return words;
    }

    // One word: (e, TopWord, TopBit, EffectiveWords, LaunchCount, Squarings, Multiplies).
    // mutant: ModPowExponentPlan.cs:Create `31 - BitOperations.LeadingZeroCount(exponent[topWord])` ->
    //         `32 - BitOperations.LeadingZeroCount(exponent[topWord])`
    // input: every row with e != 0
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0u, 0, -1, 1, 1, 0L, 0L)] // e = 0: empty walk, one launch
    [InlineData(1u, 0, 0, 1, 1, 0L, 1L)] // bit length 1: 0 squarings, 1 multiply
    [InlineData(2u, 0, 1, 1, 1, 1L, 1L)] // bit length 2: 1 squaring, popcount 1
    [InlineData(3u, 0, 1, 1, 1, 1L, 2L)] // bit length 2: 1 squaring, popcount 2
    [InlineData(0x80000000u, 0, 31, 1, 1, 31L, 1L)] // 2^31: bit length 32: 31 squarings, popcount 1
    [InlineData(0x80000001u, 0, 31, 1, 1, 31L, 2L)] // 2^31 + 1: bit length 32: 31 squarings, popcount 2
    [InlineData(0xFFFFFFFFu, 0, 31, 1, 1, 31L, 32L)] // 2^32 - 1: bit length 32: 31 squarings, popcount 32
    public void Create_OneWordExponent_PlansTheWalkOfItsTopBit(
        uint exponent, int topWord, int topBit, int effectiveWords, int launchCount, long squarings, long multiplies)
    {
        var plan = ModPowExponentPlan.Create([exponent]);

        Assert.Equal((topWord, topBit, effectiveWords, launchCount, squarings, multiplies), Describe(plan));
    }

    // 2^32 does not fit in one word: words [0, 1], top word 1, top bit 0, bit length 33: 32 squarings, popcount 1.
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_PowerOfTwoThirtyTwo_TopsTheSecondWord()
    {
        var plan = ModPowExponentPlan.Create(WordsWith(2, (1, 1u)));

        Assert.Equal((1, 0, 2, 1, 32L, 1L), Describe(plan));
    }

    // The zero words above the top word do not change the plan: 3 in 1, 4 and 16 words is bit length 2, 1 squaring,
    // popcount 2, one launch of one word.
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

        Assert.Equal((0, 1, 1, 1, 1L, 2L), Describe(plan));
    }

    // The exponent 0 in every width still plans one launch (the state setup and the copy of the result), and so does
    // an empty buffer.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    public void Create_ZeroExponentInAnyWidth_PlansOneLaunchWithAnEmptyWalk(int bufferWords)
    {
        var plan = ModPowExponentPlan.Create(WordsWith(bufferWords));

        Assert.Equal((0, -1, 1, 1, 0L, 0L), Describe(plan));
    }

    // 2^511 + 1 in 16 words: bit 511 is bit 31 of word 15, bit length 512: 511 squarings, popcount 2, 16 words in two
    // launches of 8.
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_PowerOfTwoFiveElevenPlusOneInSixteenWords_PlansTwoLaunches()
    {
        var plan = ModPowExponentPlan.Create(WordsWith(16, (0, 1u), (15, 0x80000000u)));

        Assert.Equal((15, 31, 16, 2, 511L, 2L), Describe(plan));
    }

    // A top word at index 7 is the last word of the first chunk: 8 words, one launch; bit length 7 * 32 + 1 = 225.
    // At index 8 it starts the second chunk: 9 words, two launches; bit length 8 * 32 + 1 = 257.
    // mutant: ModPowExponentPlan.cs:LaunchCount `(EffectiveWords + ChunkWords - 1) / ChunkWords` ->
    //         `EffectiveWords / ChunkWords + 1` (index 7 plans two launches)
    // mutant: ModPowExponentPlan.cs:EffectiveWords `TopWord + 1` -> `TopWord` (index 7 plans 7 words)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(7, 8, 1, 224L)]
    [InlineData(8, 9, 2, 256L)]
    public void Create_TopWordAtTheChunkBoundary_CountsTheLaunchesOfTheChunks(
        int topWord, int effectiveWords, int launchCount, long squarings)
    {
        var plan = ModPowExponentPlan.Create(WordsWith(16, (topWord, 1u)));

        Assert.Equal((topWord, 0, effectiveWords, launchCount, squarings, 1L), Describe(plan));
    }

    // All 256 bits set, in 8 words and in a 16-word buffer: top word 7, top bit 31, bit length 256: 255 squarings and
    // 256 multiplies, one launch.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(8)]
    [InlineData(16)]
    public void Create_AllOnesTwoHundredFiftySixBits_MultipliesAtEveryBit(int bufferWords)
    {
        var plan = ModPowExponentPlan.Create(
            WordsWith(bufferWords, [.. Enumerable.Range(0, 8).Select(static i => (i, 0xFFFFFFFFu))]));

        Assert.Equal((7, 31, 8, 1, 255L, 256L), Describe(plan));
    }

    // Top bit 31 of the second word: bit length = topWord * 32 + topBit + 1 = 1 * 32 + 31 + 1 = 64, so 63 squarings;
    // popcount 2 (bit 0 of word 0 and bit 31 of word 1).
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_TopBitThirtyOneOfTheSecondWord_CountsSixtyThreeSquarings()
    {
        var plan = ModPowExponentPlan.Create(WordsWith(2, (0, 1u), (1, 0x80000000u)));

        Assert.Equal((1, 31, 2, 1, 63L, 2L), Describe(plan));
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

        var expected = Describe(fromWords);
        var actual = Describe(fromBitLength);
        Assert.Equal(expected.TopWord, actual.TopWord);
        Assert.Equal(expected.TopBit, actual.TopBit);
        Assert.Equal(expected.EffectiveWords, actual.EffectiveWords);
        Assert.Equal(expected.LaunchCount, actual.LaunchCount);
        Assert.Equal(expected.Squarings, actual.Squarings);

        // The bit length does not give the number of set bits: -1 (the exponent 0 has none: 0).
        Assert.Equal(bitLength == 0 ? 0L : -1L, actual.Multiplies);
    }

    // 288 bits: top index 287 = 8 * 32 + 31, so top word 8 and top bit 31; 287 squarings; 9 words need 2 launches of 8.
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void FromBitLength_TwoHundredEightyEightBits_PlansNineWordsInTwoLaunches()
    {
        var plan = ModPowExponentPlan.FromBitLength(288);

        Assert.Equal((8, 31, 9, 2, 287L, -1L), Describe(plan));
    }
}
