namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1):
// - The model cuts where the step says: h is a / beta^(n-1) (at most n + 1 words), q is h * r / beta^(n+1), and the
//   remainder is a - q * M, in [0, 3M). The test recomputes q with divisions, not with the shifts of the model.
// - The deficit (the times the correction subtracts M) is at most 2 for every a < M * beta^n, and exactly 2 for the
//   modulus 2^(32n) - 2^(16n) + 1 with the base modulus - 3 squared (the remainder is then 2M + 9), so the correction
//   limit of 2 is reached.
// - The same holds for a = x << lz, the form of the final remainder of a ModPow with a modulus of leading zero bits.
// Expected values come from BigInteger operators on the values that the test holds.
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class NWordBarrettReferenceTests
{
    private static readonly int[] LeadingZeroCounts = [0, 1, 31, 32, 33];

    // The square of modulus - 3 for the modulus 2^(32n) - 2^(16n) + 1: modulus - 3 is -3 modulo the modulus, so the
    // true remainder is 9, and the step leaves 9 + 2M.
    // mutant: NWordBarrettReference.Reduce `a >> ((words - 1) * BitsPerWord)` -> `a >> (words * BitsPerWord)` (h is
    // one word short, q is too small by a factor of beta, and the H check and the deficit check fail)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(34)]
    [InlineData(64)]
    public void Reduce_SquareOfNearModulusBase_HasDeficitExactlyTwo(int words)
    {
        var modulus = (BigInteger.One << (32 * words)) - (BigInteger.One << (16 * words)) + 1;
        var baseValue = modulus - 3;
        var normalized = NWordBarrettReference.NormalizedModulus(modulus, words);
        var reciprocal = NWordBarrettReference.Reciprocal(normalized, words);
        var a = baseValue * baseValue;

        var result = NWordBarrettReference.Reduce(a, normalized, reciprocal, words);

        // 9 is the remainder that the modulus gives; the model's is that plus two moduli.
        Assert.Equal(modulus, normalized);
        AssertStep(a, normalized, reciprocal, words, result);
        Assert.Equal(2, result.Deficit);
        Assert.Equal(new BigInteger(9), a % modulus);
        Assert.Equal(9 + 2 * modulus, result.Remainder);
    }

    // Coverage witness for the case that the correction needs the base >= M reduction: a = b with b >= M is below
    // M * beta^n, and the model still gives a remainder in [0, 3M).
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(33)]
    public void Reduce_BaseAboveModulus_RemainderIsInRangeWithDeficitAtMostTwo(int words)
    {
        var modulus = (BigInteger.One << (32 * words - 1)) + 1;
        var baseValue = (BigInteger.One << (32 * words)) - 1;
        var normalized = NWordBarrettReference.NormalizedModulus(modulus, words);
        var reciprocal = NWordBarrettReference.Reciprocal(normalized, words);

        var result = NWordBarrettReference.Reduce(baseValue, normalized, reciprocal, words);

        AssertStep(baseValue, normalized, reciprocal, words, result);
    }

    // Random x, y < M (the values of the ladder), a = x * y: the step stays in the cuts, the remainder is in [0, 3M)
    // and the deficit is at most 2.
    // mutant: NWordBarrettReference.Reduce `product >> ((words + 1) * BitsPerWord)`
    // -> `product >> (words * BitsPerWord)` (q is a factor of beta too large, so the remainder is negative: the
    // quotient check, the remainder range check and the deficit range check in AssertStep fail)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1, 11)]
    [InlineData(2, 12)]
    [InlineData(3, 13)]
    [InlineData(4, 14)]
    [InlineData(33, 15)]
    [InlineData(34, 16)]
    [InlineData(64, 17)]
    public void Reduce_RandomProductsBelowModulus_RemainderIsInRangeAndDeficitIsAtMostTwo(int words, int seed)
    {
        var random = new Random(seed);
        var maxDeficit = 0;
        foreach (var leadingZeros in LeadingZeroCounts.Where(lz => lz < words * 32))
        {
            var modulus = RandomWithBitLength(random, words * 32 - leadingZeros);
            var normalized = NWordBarrettReference.NormalizedModulus(modulus, words);
            var reciprocal = NWordBarrettReference.Reciprocal(normalized, words);
            for (var i = 0; i < 40; i++)
            {
                var a = RandomBelow(random, normalized) * RandomBelow(random, normalized);

                var result = NWordBarrettReference.Reduce(a, normalized, reciprocal, words);

                AssertStep(a, normalized, reciprocal, words, result);
                maxDeficit = Math.Max(maxDeficit, result.Deficit);
            }
        }

        // A random input rarely misses by more than 1, so this is a bound that the loop reached, not a witness of 2.
        Assert.InRange(maxDeficit, 0, 2);
    }

    // The final remainder of a ModPow reduces x << lz for x < modulus: the value is below M = modulus << lz.
    // mutant: NWordBarrettReference.LeadingZeroBits `words * BitsPerWord - (int)modulus.GetBitLength()` -> `+ 1` (M is
    // not normalized, r is a bit too small and the deficit leaves [0, 2] or the range check throws)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(33)]
    [InlineData(64)]
    public void Reduce_ValueShiftedByLeadingZeros_IsInRangeAndRemainderIsCongruent(int words)
    {
        var random = new Random(2132 + words);
        var leadingZeroCounts = new[] { 0, 1, 31, 32, 33, 32 * words - 1 };
        foreach (var leadingZeros in leadingZeroCounts.Where(lz => lz < words * 32))
        {
            var modulus = RandomWithBitLength(random, 32 * words - leadingZeros);
            var normalized = NWordBarrettReference.NormalizedModulus(modulus, words);
            var reciprocal = NWordBarrettReference.Reciprocal(normalized, words);
            Assert.Equal(leadingZeros, NWordBarrettReference.LeadingZeroBits(modulus, words));
            foreach (var x in new[] { BigInteger.Zero, BigInteger.One, modulus - 1, RandomBelow(random, modulus) })
            {
                var a = x << leadingZeros;

                var result = NWordBarrettReference.Reduce(a, normalized, reciprocal, words);

                // x * 2^lz mod M = (x mod modulus) * 2^lz, because M = modulus * 2^lz.
                AssertStep(a, normalized, reciprocal, words, result);
                Assert.Equal((x % modulus) << leadingZeros, a % normalized);
            }
        }
    }

    // A power-of-two modulus has r = 2 * beta^n exactly (n + 1 words), not the floor of (beta^(2n) - 1) / M.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(33)]
    public void Reciprocal_PowerOfTwoModulus_IsTwiceBetaToTheN(int words)
    {
        var normalized = BigInteger.One << (32 * words - 1);

        var reciprocal = NWordBarrettReference.Reciprocal(normalized, words);

        Assert.Equal(BigInteger.One << (32 * words + 1), reciprocal);
    }

    // Checks one step against the formulas of the step written with divisions: h = floor(a / beta^(n-1)) has at most
    // n + 1 words, q = floor(h * r / beta^(n+1)), the remainder is a - q * M in [0, 3M), and the deficit is 0 to 2.
    private static void AssertStep(
        BigInteger a, BigInteger normalized, BigInteger reciprocal, int words, NWordBarrettReference.Result result)
    {
        var h = a / BigInteger.Pow(BigInteger.One << 32, words - 1);
        var q = h * reciprocal / BigInteger.Pow(BigInteger.One << 32, words + 1);

        Assert.Equal(h, result.H);
        Assert.True(result.H < BigInteger.One << (32 * (words + 1)), "h has more than n + 1 words");
        Assert.Equal(q, result.Quotient);
        Assert.Equal(a - q * normalized, result.Remainder);
        Assert.True(
            result.Remainder.Sign >= 0 && result.Remainder < 3 * normalized, "the remainder is outside [0, 3M)");
        Assert.InRange(result.Deficit, 0, 2);
    }

    private static BigInteger RandomWithBitLength(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        var value = new BigInteger(bytes) & ((BigInteger.One << bits) - 1);
        return value | (BigInteger.One << (bits - 1));
    }

    private static BigInteger RandomBelow(Random random, BigInteger bound)
    {
        var bytes = new byte[(int)bound.GetByteCount(isUnsigned: true) + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        return new BigInteger(bytes) % bound;
    }
}
