#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Tests of <see cref="HalfOrderSmoothPart"/>, the part <c>L(E)</c> of <c>(N - 1) / 2</c> made of the primes up to
/// <c>2^24</c> that the order rule of <see cref="PietrzakProofVerifier"/> raises both sides to.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-oracle</b>: <c>L(E)</c> equals the value of an independent computation (Python, trial division
/// of <c>(N - 1) / 2</c> by every prime up to <c>2^24</c>) for exponents with prime powers, with prime factors on both
/// sides of <c>2^16</c> and of one tenth of <c>2^24</c>, and with <c>L = (N - 1) / 2</c>.</description></item>
/// <item><description><b>P-trial-division</b>: <c>L(E)</c> equals trial division of <c>(N - 1) / 2</c> done in the test
/// with <see cref="BigInteger"/>, so that the residue test of <c>M mod p</c> and the valuation loop are checked against a
/// computation that shares neither.</description></item>
/// </list>
/// </para>
/// </remarks>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class HalfOrderSmoothPartTests
{
    // Values from trial division of M = 2^(2E) - 2^(E-1) + 5 by every prime up to 2^24 (Python, reference/vectors.json and
    // a sweep of E = 1..120). Witnesses of the branches of the algorithm:
    //   E = 7, 15, 27, 87: a prime square divides M (5^2, 13^2, 5^2, 5^2), so the valuation loop runs more than once.
    //   E = 11, 51: a prime factor between 2^16 and 2^24 / 10 (838657, 1543013).
    //   E = 16, 17, 20, 36, 44, 94: a prime factor above 2^24 / 10 and below 2^24 (5780531, 2263777, 13735819, ...).
    //   E = 3, 5, 11, 16, 17, 20: L = M, the whole half order is smooth.
    //   E = 31, 87, 157: only part of M is smooth (the rest is a large prime or a product of them).
    public static TheoryData<int, string> KnownExponents =>
        new()
        {
            { 2, "19" },
            { 3, "65" },
            { 4, "253" },
            { 5, "1013" },
            { 7, "16325" },
            { 11, "4193285" },
            { 15, "1073725445" },
            { 16, "4294934533" },
            { 17, "17179803653" },
            { 20, "1099511103493" },
            { 27, "75749375" },
            { 29, "281" },
            { 31, "5" },
            { 32, "4391869" },
            { 36, "14344920387011" },
            { 41, "26339" },
            { 44, "1114760236139" },
            { 51, "456245798905" },
            { 61, "1759" },
            { 63, "18005" },
            { 87, "325" },
            { 94, "464100225290302403" },
            { 95, "14852621345" },
            { 157, "57322728048432773" },
        };

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(KnownExponents))]
    public void Of_KnownExponents_MatchesOracle(int e, string expected)
    {
        // L is the full prime-power part of (N - 1) / 2 up to 2^24; each branch of the algorithm has a named exponent above.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:Compute `power = next;` -> `break;`
        // input: E = 7, 15, 27, 87 (prime squares)
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:PrimeBound `1 << 24` -> `1_677_721`
        // input: E = 16, 17, 20, 36, 44, 94 (a prime factor above 2^24 / 10)
        Assert.Equal(BigInteger.Parse(expected), HalfOrderSmoothPart.Of(e));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ExponentOne_IncludesThePowerOfTwo()
    {
        // N(1) = 17 and (N - 1) / 2 = 8 = 2^3: the only exponent where 2 divides M, with valuation 3. A valuation loop
        // that stops when p^j passes the bit length of N would return 4.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:Compute `power = next;` -> `break;`
        Assert.Equal(new BigInteger(8), HalfOrderSmoothPart.Of(1));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ExponentBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HalfOrderSmoothPart.Of(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => HalfOrderSmoothPart.Of(-5));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_ExponentsOneToTwentyFour_MatchesTrialDivisionOfTheHalfOrder()
    {
        // L = prod p^v_p(M) over p <= 2^24, written by dividing M itself; also L divides M and L is the same on a second call (cache).
        for (var e = 1; e <= 24; e++)
        {
            var half = (BigInteger.One << (2 * e)) - (BigInteger.One << (e - 1)) + 5;
            var expected = FermatTestMath.SmoothPartOfHalfOrder(e);

            var actual = HalfOrderSmoothPart.Of(e);

            Assert.True(expected == actual, $"E = {e}: expected {expected}, got {actual}.");
            Assert.True((half % actual).IsZero, $"E = {e}: L does not divide (N - 1) / 2.");
            Assert.Equal(actual, HalfOrderSmoothPart.Of(e));
        }
    }
}
