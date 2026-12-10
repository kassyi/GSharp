using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1):
// - M is the modulus shifted left by its leading zero bits in n words (top bit set), and r = floor(beta^(2n) / M) is
//   exact: r * M <= beta^(2n) < (r + 1) * M, read from the device buffer itself. A ModPow value test cannot see r being
//   one off, because the correction absorbs it, so r is read directly.
// - A power-of-two modulus gives r = 2 * beta^n exactly (n + 1 words), not the floor of (beta^(2n) - 1) / M.
// Expected values are computed from the BigInteger modulus that the test holds.
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class NWordBarrettConstantsTests
{
    // mutant: NWordBarrett.cs:ComputeConstants `2 * n * BigIntWidths.BitsPerWord` (T) -> `... + 1` and `... - 1`
    // input: every row (r is off by a factor of two, so r * M <= beta^(2n) or beta^(2n) < (r + 1) * M fails)
    // mutant: NWordBarrett.cs:ComputeConstants `reciprocal.CopyFrom(estimate, numWords: n + 1)` -> `numWords: n`
    // input: every row (r >= beta^n always has a nonzero word n, which the copy drops)
    // mutant: NWordBarrett.cs:ComputeConstants `GpuBigIntMath.ShiftLeftUnchecked(modulus, leadingZeroBits, normalized)`
    // -> `leadingZeroBits - 1` (M is not normalized: the Modulus and the top-bit checks fail)
    // input: the rows with leading zero bits
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(33)]
    [InlineData(64)]
    [InlineData(70)]
    [InlineData(280)]
    [InlineData(512)]
    [InlineData(1024)]
    public void ComputeConstants_ModuliOfEveryShape_GiveExactReciprocal(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var random = new Random(4000 + words);
        var beta2n = BigInteger.One << (64 * words);

        foreach (var modulus in Moduli(random, words))
        {
            using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));

            using var constants = NWordBarrett.ComputeConstants(gpuModulus);

            var leadingZeros = 32 * words - (int)modulus.GetBitLength();
            var normalized = modulus << leadingZeros;
            var reciprocal = constants.Reciprocal.ToBigInteger();
            Assert.Equal(leadingZeros, constants.LeadingZeroBits);
            Assert.Equal(words, constants.Modulus.NumWords);
            Assert.Equal(words + 1, constants.Reciprocal.NumWords);
            Assert.Equal(normalized, constants.Modulus.ToBigInteger());

            // r is the floor of beta^(2n) / M: r * M <= beta^(2n) < (r + 1) * M.
            Assert.True(reciprocal * normalized <= beta2n, $"n {words}, modulus {modulus:X}: r * M exceeds beta^(2n)");
            Assert.True(beta2n < (reciprocal + 1) * normalized, $"n {words}, modulus {modulus:X}: r is too small");
        }
    }

    // mutant: NWordBarrett.cs:ComputeConstants the same T and copy mutants as above, in the case that has no slack: for
    // M = 2^(32n - 1) the exact value 2 * beta^n has its top bit in word n, one bit above the words of a copy of n.
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 0)]
    [InlineData(1, 31)]
    [InlineData(2, 0)]
    [InlineData(2, 31)]
    [InlineData(33, 0)]
    [InlineData(33, 31)]
    [InlineData(33, 32)]
    [InlineData(64, 0)]
    [InlineData(64, 32 * 64 - 1)]
    public void ComputeConstants_PowerOfTwoModulus_GivesTwiceBetaToTheN(int words, int leadingZeros)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var modulus = BigInteger.One << (32 * words - 1 - leadingZeros);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));

        using var constants = NWordBarrett.ComputeConstants(gpuModulus);

        Assert.Equal(leadingZeros, constants.LeadingZeroBits);
        Assert.Equal(BigInteger.One << (32 * words - 1), constants.Modulus.ToBigInteger());
        Assert.Equal(BigInteger.One << (32 * words + 1), constants.Reciprocal.ToBigInteger());
    }

    // The contract only: without the zero check of ComputeConstants, a zero modulus is shifted to 0 and the initial
    // guess of the reciprocal throws the same DivideByZeroException, so no one-line change of the check turns this red.
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ComputeConstants_ZeroModulus_ThrowsDivideByZeroException()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        using var gpuModulus = new GpuBigUInt(workspace, 3);

        Assert.Throws<DivideByZeroException>(() => NWordBarrett.ComputeConstants(gpuModulus));
    }

    // The top bit alone, just above it, all ones, 2^(32n) - 2^(16n) + 1, 2^(32(n-1)) + 1 (31 leading zero bits), and
    // random values of full width and of 31 leading zero bits.
    private static List<BigInteger> Moduli(Random random, int words)
    {
        var top = BigInteger.One << (32 * words - 1);
        var list = new List<BigInteger>
        {
            top,
            top + 1,
            (BigInteger.One << (32 * words)) - 1,
            (BigInteger.One << (32 * words)) - (BigInteger.One << (16 * words)) + 1,
            (BigInteger.One << (32 * words - 32)) | 1,
            RandomWithBitLength(random, 32 * words),
            RandomWithBitLength(random, 32 * words - 31),
            RandomWithBitLength(random, 32 * words - 31),
        };
        return list;
    }

    private static BigInteger RandomWithBitLength(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        var value = new BigInteger(bytes) & ((BigInteger.One << bits) - 1);
        return value | (BigInteger.One << (bits - 1));
    }

    private static uint[] ToWords(BigInteger value, int words)
    {
        var result = new uint[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (uint)(value & uint.MaxValue);
            value >>= 32;
        }

        return result;
    }
}
