#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Tests of <see cref="HalfOrderSmoothPart"/>, the part <c>L(E)</c> of <c>(N - 1) / 2</c> made of the primes up to
/// <c>2^28</c> that the order rule of <see cref="PietrzakProofVerifier"/> raises both sides to.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-oracle</b>: <c>L(E)</c> equals the value of an independent computation (Python, trial division
/// of <c>(N - 1) / 2</c> by every prime up to <c>2^28</c>) for exponents with prime powers, with prime factors on both
/// sides of <c>2^16</c>, <c>2^24</c> and of one tenth of <c>2^28</c>, and with <c>L = (N - 1) / 2</c>.</description></item>
/// <item><description><b>P-trial-division</b>: <c>L(E)</c> for a small bound equals trial division of <c>(N - 1) / 2</c>
/// done in the test with <see cref="BigInteger"/>, so that the residue test of <c>M mod p</c> and the valuation loop are
/// checked against a computation that shares neither.</description></item>
/// <item><description><b>P-bound</b>: a prime factor equal to the bound is included and one above it is not.</description></item>
/// <item><description><b>P-sieve</b>: the segmented sieve visits exactly the odd primes: the counts match <c>pi(x)</c> at
/// <c>2^16</c>, <c>2^20</c>, at bounds that end a segment and that start the next, and at <c>2^28</c>.</description></item>
/// </list>
/// </para>
/// </remarks>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class HalfOrderSmoothPartTests
{
    // Values from trial division of M = 2^(2E) - 2^(E-1) + 5 by every prime up to 2^28 (Python, M mod p from two modular
    // powers of 2; a sweep of E = 1..200). Witnesses of the branches of the algorithm:
    //   E = 7, 27, 87: a prime square divides M (5^2, 5^2, 5^2), so the valuation loop runs more than once.
    //   E = 11, 51: a prime factor between 2^16 and 2^24 / 10 (838657, 1543013).
    //   E = 16, 94: a prime factor above 2^24 / 10 and below 2^24 (5780531, ...).
    //   E = 25, 43, 95, 157: a prime factor between 2^24 and 2^28 / 10 (17012773, 25097791, 22055707, 24085333).
    //   E = 27, 30, 45, 58: a prime factor above 2^28 / 10 and below 2^28 (237815803, 237599573, 46706659, 58577459).
    //   E = 11, 16, 25, 27, 30: L = M, the whole half order is smooth.
    //   E = 29, 31, 87, 94, 157: only part of M is smooth (the rest is a large prime or a product of them).
    public static TheoryData<int, string> KnownExponents =>
        new()
        {
            { 7, "16325" },
            { 11, "4193285" },
            { 16, "4294934533" },
            { 25, "1125899890065413" },
            { 27, "18014398442373125" },
            { 29, "281" },
            { 30, "1152921504069976069" },
            { 31, "5" },
            { 43, "149708323315" },
            { 45, "202660193401" },
            { 51, "456245798905" },
            { 58, "32670152719311104865627709" },
            { 87, "325" },
            { 94, "464100225290302403" },
            { 95, "327585064567265915" },
            { 157, "1380636993514943465818409" },
        };

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(KnownExponents))]
    public void Of_KnownExponents_MatchesOracle(int e, string expected)
    {
        // L is the full prime-power part of (N - 1) / 2 up to 2^28; each branch of the algorithm has a named exponent above.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:SmoothPartVisitor.Visit `Result *= power;` -> `Result *= prime;` (E = 7, 27, 87: prime squares)
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:PrimeBound `1 << 28` -> `1 << 24` (E = 25, 27, 30, 43, 45, 58, 95, 157)
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:PrimeBound `1 << 28` -> `26_843_545` (E = 27, 30, 45, 58: a prime factor above 2^28 / 10)
        Assert.Equal(BigInteger.Parse(expected), HalfOrderSmoothPart.Of(e));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(11, 838_657, "4193285")]
    [InlineData(11, 838_656, "5")]
    [InlineData(11, 65_536, "5")]
    [InlineData(11, 4, "1")]
    [InlineData(11, 5, "5")]
    [InlineData(51, 4_549, "295685")]
    [InlineData(51, 4_548, "65")]
    [InlineData(51, 1_543_013, "456245798905")]
    public void Of_BoundAtAPrimeFactorOrJustBelow_IncludesThePrimeOnlyWhenItIsWithinTheBound(int e, int bound, string expected)
    {
        // 838657 and 4549 and 1543013 are prime factors of M(11) and M(51): the bound is inclusive. The bounds 4, 5 and 65_536 are
        // the ends of the smallest prime and of a segment of the sieve (2 * 32_768 odd numbers).
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:VisitOddPrimes `lo <= bound` -> `lo < bound`
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:VisitOddPrimes `(bound - lo) / 2 + 1` -> `(bound - lo) / 2`
        Assert.Equal(BigInteger.Parse(expected), HalfOrderSmoothPart.Of(e, bound));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ExponentOne_IncludesThePowerOfTwo()
    {
        // N(1) = 17 and (N - 1) / 2 = 8 = 2^3: the only exponent where 2 divides M, with valuation 3. A valuation loop
        // that stops when p^j passes the bit length of N would return 4.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:SmoothPartVisitor.Visit `power = next;` -> `return;`
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:Compute `visitor.Visit(2);` removed
        Assert.Equal(new BigInteger(8), HalfOrderSmoothPart.Of(1));
        Assert.Equal(new BigInteger(8), HalfOrderSmoothPart.Of(1, 2));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ExponentBelowOneOrBoundBelowTwo_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HalfOrderSmoothPart.Of(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => HalfOrderSmoothPart.Of(-5));
        Assert.Throws<ArgumentOutOfRangeException>(() => HalfOrderSmoothPart.Of(5, 1));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_ExponentsOneToSixtyForSmallBounds_MatchesTrialDivisionOfTheHalfOrder()
    {
        // L = prod p^v_p(M) over p <= bound, written by dividing M itself; also L divides M and L is the same on a second call (cache).
        // The bounds put the prime factors of M(E) on both sides: 2^12 and 2^16 cut inside the factors of E = 11, 51, 63.
        foreach (var bound in new[] { 1 << 12, 1 << 16 })
        {
            for (var e = 1; e <= 60; e++)
            {
                var half = (BigInteger.One << (2 * e)) - (BigInteger.One << (e - 1)) + 5;
                var expected = FermatTestMath.SmoothPartOfHalfOrder(e, bound);

                var actual = HalfOrderSmoothPart.Of(e, bound);

                Assert.True(expected == actual, $"E = {e}, bound {bound}: expected {expected}, got {actual}.");
                Assert.True((half % actual).IsZero, $"E = {e}, bound {bound}: L does not divide (N - 1) / 2.");
                Assert.Equal(actual, HalfOrderSmoothPart.Of(e, bound));
            }
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2, 0L)]
    [InlineData(3, 1L)]
    [InlineData(4, 1L)]
    [InlineData(10, 3L)]
    [InlineData(65_536, 6_541L)]
    [InlineData(65_537, 6_542L)]
    [InlineData(65_535, 6_541L)]
    [InlineData(131_074, 12_250L)]
    [InlineData(1 << 20, 82_024L)]
    [InlineData(1_048_576 + 1, 82_024L)]
    public void VisitOddPrimes_SmallBounds_CountsTheOddPrimes(int bound, long expected)
    {
        // pi(2^16) = 6542, pi(2^20) = 82025 (both count the prime 2, which is not visited); 65_537 is the prime after
        // the end of one segment (2 * 32_768 odd numbers cover 3 .. 65_537), 131_074 the end of the second.
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:SieveSegment `var square = (long)q * q;` -> `var square = (long)q * q + 2L * q;`
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/HalfOrderSmoothPart.cs:SieveSegment `(lo + q - 1) / q * q` -> `lo / q * q`
        var visitor = new CountingVisitor();

        HalfOrderSmoothPart.VisitOddPrimes(bound, ref visitor);

        Assert.Equal(expected, visitor.Count);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void VisitOddPrimes_PublicBound_CountsTheOddPrimesAndEndsAtTheLargestPrime()
    {
        // pi(2^28) = 14630843 (Python, sieve of Eratosthenes); the largest prime below 2^28 is 2^28 - 57.
        var visitor = new CountingVisitor();

        HalfOrderSmoothPart.VisitOddPrimes(HalfOrderSmoothPart.PrimeBound, ref visitor);

        Assert.Equal(14_630_842L, visitor.Count);
        Assert.Equal((1UL << 28) - 57, visitor.Last);
    }

    private struct CountingVisitor : HalfOrderSmoothPart.IPrimeVisitor
    {
        public long Count;

        public ulong Last;

        public void Visit(ulong prime)
        {
            Count++;
            Last = prime;
        }
    }
}
