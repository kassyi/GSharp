#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>Tests of <see cref="PietrzakArithmetic.PowAbs"/> on the host modulus, against <see cref="BigInteger"/>.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class PietrzakArithmeticTests
{
    public static TheoryData<int> Exponents =>
        new()
        {
            { 5 },
            { 31 },
        };

    // Exponent 1 is the early return; 2 and 3 have one and two bits below the top; 5 and 65 have a zero run; 325 is the
    // exponent of the E = 87 vector; 2^40 + 1 and 2^100 + 7 are wider than one and two words.
    private static readonly BigInteger[] s_powers =
    [
        1, 2, 3, 5, 65, 325, (BigInteger.One << 40) + 1, (BigInteger.One << 100) + 7,
    ];

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Exponents))]
    public void PowAbs_ExponentsOfEveryShape_MatchesModPowInSignedForm(int e)
    {
        using var modulus = new QuadraticHostModulus(e);
        var n = ModulusOf(e);
        var random = new Random(1412 + e);

        foreach (var exponent in s_powers)
        {
            // One value below N / 2 and one above it, so that the sign of the input is not what makes the result signed.
            foreach (var x in new[] { RandomBelow(random, n / 2) + 1, (n / 2) + 1 + RandomBelow(random, n / 2 - 1) })
            {
                var math = new PietrzakArithmetic(modulus);

                var actual = math.PowAbs(ToWords(x, modulus.Words), exponent);

                // |x^exponent mod N| and bitLength(exponent) - 1 squarings (none for exponent 1).
                // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakArithmetic.cs:PowAbs `var bit = bits - 2` -> `var bit = bits - 3`
                // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakArithmetic.cs:PowAbs `Squarings += bits - 1;` -> `Squarings += bits;`
                Assert.Equal(Signed(BigInteger.ModPow(x, exponent, n), n), FromWords(actual));
                Assert.Equal((long)exponent.GetBitLength() - 1, math.Squarings);
            }
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void PowAbs_ExponentZeroOrNegative_Throws()
    {
        using var modulus = new QuadraticHostModulus(5);
        var words = ToWords(3, modulus.Words);

        var zero = Record.Exception(() => new PietrzakArithmetic(modulus).PowAbs(words, BigInteger.Zero));
        var negative = Record.Exception(() => new PietrzakArithmetic(modulus).PowAbs(words, BigInteger.MinusOne));

        Assert.IsType<ArgumentOutOfRangeException>(zero);
        Assert.IsType<ArgumentOutOfRangeException>(negative);
    }
}
