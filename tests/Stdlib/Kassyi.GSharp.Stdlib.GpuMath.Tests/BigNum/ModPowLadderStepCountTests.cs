#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Host-only tests of the step count of the ModPow ladder (<see cref="ModPowZeroSyncController.CountLadderSteps"/>):
/// popcount + bit length - 1 steps, 0 for the exponent 0, however wide the buffer around the exponent is.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public sealed class ModPowLadderStepCountTests
{
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0UL, 1, 0)]
    [InlineData(0UL, 2, 0)]
    [InlineData(1UL, 1, 1)]
    [InlineData(1UL, 4, 1)]
    [InlineData(2UL, 1, 2)] // 1 multiply + 1 square
    [InlineData(2UL, 4, 2)]
    [InlineData(65537UL, 1, 18)] // popcount 2 + (bit length 17 - 1)
    [InlineData(65537UL, 2, 18)]
    [InlineData(65537UL, 4, 18)]
    public void CountLadderSteps_SmallExponentInBufferOfAnyWidth_IsPopcountPlusBitLengthMinusOne(
        ulong exponent,
        int expWords,
        int expectedSteps)
    {
        var hostExp = new uint[expWords];
        hostExp[0] = (uint)exponent;

        // The padding words above the top bit must not add a single step.
        // mutant: ModPowZeroSyncController.cs:WalkLadder `if (j < top - 1)` -> `if (j < top)` (19 steps for 65537)
        Assert.Equal(expectedSteps, ModPowZeroSyncController.CountLadderSteps(hostExp, expWords));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CountLadderSteps_256BitAllOnes_Is511()
    {
        var hostExp = new uint[8];
        Array.Fill(hostExp, uint.MaxValue);

        // 256 multiplies + 255 squares.
        Assert.Equal(511, ModPowZeroSyncController.CountLadderSteps(hostExp, 8));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CountLadderSteps_256BitExponentInA64WordBuffer_IgnoresTheZeroWords()
    {
        var exponent = ZeroSyncOperands.GenerateFullWidthBigInteger(new Random(2132), 256);
        var hostExp = new uint[64];
        for (var i = 0; i < 8; i++)
        {
            hostExp[i] = (uint)((exponent >> (32 * i)) & uint.MaxValue);
        }

        var popCount = 0L;
        foreach (var b in exponent.ToByteArray(isUnsigned: true))
        {
            popCount += BitOperations.PopCount(b);
        }

        Assert.Equal(popCount + 256 - 1, ModPowZeroSyncController.CountLadderSteps(hostExp, 64));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CountLadderSteps_RentedArrayWithGarbageBeyondExpWords_CountsOnlyTheFirstExpWords()
    {
        // ArrayPool rents an array at least expWords long; the words after expWords hold what the last user left.
        const int ExpWords = 2;
        uint[] hostExp = [65537u, 0u, uint.MaxValue, 0x80000000u, 0x12345678u, 1u, uint.MaxValue, 7u];

        // 65537: popcount 2 + (bit length 17 - 1) = 18 steps, whatever lies beyond the second word.
        // mutant: ModPowZeroSyncController.cs:BitLength `for (var i = expWords - 1; i >= 0; i--)`
        // -> `for (var i = hostExp.Length - 1; i >= 0; i--)` (the walk would start from the garbage)
        Assert.Equal(18L, ModPowZeroSyncController.CountLadderSteps(hostExp, ExpWords));
    }

    // wordIndex * 32 passes int.MaxValue from wordIndex 2^26 on; the bit length must not wrap there. The largest
    // buffer an int word count allows (int.MaxValue words, top word index int.MaxValue - 1) has a bit length of at
    // most 2^36 - 32, so its top bit is at most bit 2^36 - 33.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0x1u, 1L)]
    [InlineData(0, 0x80000000u, 32L)]
    [InlineData(1, 0x1u, 33L)]
    [InlineData((1 << 26) - 1, 0x80000000u, 1L << 31)]
    [InlineData(1 << 26, 0x1u, (1L << 31) + 1)]
    [InlineData(1 << 26, 0x80000000u, (1L << 31) + 32)]
    [InlineData(int.MaxValue - 1, 0x80000000u, (long)int.MaxValue * 32)]
    public void BitLengthOfTopWord_WordIndexPastTheIntBoundary_DoesNotWrap(int wordIndex, uint word, long expected)
    {
        // mutant: ModPowZeroSyncController.cs:BitLengthOfTopWord `(long)wordIndex * 32` -> `wordIndex * 32`
        Assert.Equal(expected, ModPowZeroSyncController.BitLengthOfTopWord(wordIndex, word));
    }
}
