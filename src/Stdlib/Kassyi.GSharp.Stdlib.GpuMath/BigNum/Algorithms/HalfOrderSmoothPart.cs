using System.Collections.Concurrent;
using System.Numerics;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Computes <c>L(E)</c>, the part of <c>M = (N - 1) / 2 = 2^(2E) - 2^(E-1) + 5</c> made of the primes up to
/// <see cref="PrimeBound"/>: <c>L = prod p^v_p(M)</c> over the primes <c>p &lt;= 2^28</c>, for <c>N = N(E)</c>.
/// </summary>
/// <remarks>
/// <para>
/// When <c>N</c> is prime, <c>Z_N^* / {+-1}</c> is cyclic of order <c>M</c>, and raising to <c>L</c> maps it onto a
/// group whose order has no prime factor up to <see cref="PrimeBound"/>. <see cref="PietrzakProofVerifier"/> uses that
/// to refuse a composite verdict that a prover reached by claiming a residue off by an element of such a small order,
/// and the soundness bound of the mixed copies of the proof is stated for orders above the bound.
/// </para>
/// <para>
/// <c>M</c> is never built: for each prime <c>p</c>, <c>M mod p = 4x^2 - x + 5</c> with <c>x = 2^(E-1) mod p</c>, which
/// fits 64-bit arithmetic because <c>p &lt; 2^32</c> (the product is below <c>2^34 * 2^32</c>, reduced between factors).
/// Only a prime that divides <c>M</c> (a few per exponent) gets the <see cref="BigInteger"/> valuation loop. The primes
/// come from a segmented sieve over the odd numbers, so the table of all 14.6 million primes up to <c>2^28</c> is never
/// held.
/// </para>
/// </remarks>
internal static class HalfOrderSmoothPart
{
    /// <summary>
    /// The primes <c>p</c> with <c>p &lt;= PrimeBound</c> are divided out of <c>M</c> by the public verification. The bound
    /// is part of the soundness statement of the proof format: a forgery through an element whose order has a prime
    /// factor above it passes each of the three mixed copies with probability at most <c>1 / PrimeBound</c>.
    /// </summary>
    public const int PrimeBound = 1 << 28;

    /// <summary>The number of odd numbers one segment of the sieve covers (a 32 KiB flag array).</summary>
    private const int SegmentOdds = 1 << 15;

    private static readonly ConcurrentDictionary<(int Exponent, int Bound), BigInteger> s_cache = new();

    /// <summary>Returns <c>L</c> for <c>N(E)</c> and <see cref="PrimeBound"/>; the result is cached per exponent.</summary>
    /// <param name="e">The exponent <c>E</c>, at least 1.</param>
    /// <returns>The product of the prime powers of <c>(N - 1) / 2</c> over the primes up to <see cref="PrimeBound"/>.</returns>
    public static BigInteger Of(int e) => Of(e, PrimeBound);

    /// <summary>Returns <c>L</c> for <c>N(E)</c> and the primes up to <paramref name="primeBound"/>; cached per pair.</summary>
    /// <param name="e">The exponent <c>E</c>, at least 1.</param>
    /// <param name="primeBound">The largest prime to divide out, at least 2 (tests use a small bound to stay fast).</param>
    /// <returns>The product of the prime powers of <c>(N - 1) / 2</c> over the primes up to <paramref name="primeBound"/>.</returns>
    public static BigInteger Of(int e, int primeBound)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(e, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(primeBound, 2);
        return s_cache.GetOrAdd((e, primeBound), static key => Compute(key.Exponent, key.Bound));
    }

    private static BigInteger Compute(int e, int primeBound)
    {
        var visitor = new SmoothPartVisitor { Exponent = (uint)(e - 1), Result = BigInteger.One };
        visitor.Visit(2);
        VisitOddPrimes(primeBound, ref visitor);
        return visitor.Result;
    }

    /// <summary>Receives the primes of <see cref="VisitOddPrimes{TVisitor}"/> in increasing order.</summary>
    internal interface IPrimeVisitor
    {
        /// <summary>Handles one prime.</summary>
        /// <param name="prime">The prime.</param>
        void Visit(ulong prime);
    }

    /// <summary>
    /// Calls <paramref name="visitor"/> for every odd prime up to <paramref name="bound"/> in increasing order, from a
    /// segmented sieve over the odd numbers. A struct visitor keeps the 14.6 million calls of the public bound free of
    /// delegate calls and allocations.
    /// </summary>
    /// <param name="bound">The largest number to consider.</param>
    /// <param name="visitor">The receiver of the primes.</param>
    /// <typeparam name="TVisitor">The visitor type.</typeparam>
    internal static void VisitOddPrimes<TVisitor>(int bound, ref TVisitor visitor)
        where TVisitor : struct, IPrimeVisitor
    {
        // Index i of a segment stands for the odd number lo + 2i.
        var basePrimes = OddPrimesUpToSquareRoot(bound);
        var composite = new bool[SegmentOdds];
        for (long lo = 3; lo <= bound; lo += 2L * SegmentOdds)
        {
            var count = (int)Math.Min(SegmentOdds, (bound - lo) / 2 + 1);
            SieveSegment(composite.AsSpan(0, count), lo, basePrimes);
            for (var i = 0; i < count; i++)
            {
                if (!composite[i])
                {
                    visitor.Visit((ulong)(lo + 2L * i));
                }
            }
        }
    }

    /// <summary>
    /// Multiplies <see cref="Result"/> by the largest power of each visited prime that divides <c>M</c>.
    /// </summary>
    private struct SmoothPartVisitor : IPrimeVisitor
    {
        public uint Exponent;

        public BigInteger Result;

        public void Visit(ulong prime)
        {
            var x = PowerOfTwoModulo(Exponent, prime);

            // M mod p = 4x^2 - x + 5, written with non-negative terms: (4x mod p) * x < 2^56.
            if (((4 * x % prime * x) + 5 + (prime - x)) % prime != 0)
            {
                return;
            }

            // Largest power of p that divides M. M > 0, so p^j exceeds M and the loop ends.
            BigInteger power = prime;
            while (true)
            {
                var next = power * prime;
                var xMod = BigInteger.ModPow(2, Exponent, next);
                if (((4 * xMod * xMod) - xMod + 5) % next != 0)
                {
                    Result *= power;
                    return;
                }

                power = next;
            }
        }
    }

    /// <summary>Returns <c>2^exponent mod p</c> for a prime <c>p</c> below 2^32, reading the exponent bits from the top.</summary>
    private static ulong PowerOfTwoModulo(uint exponent, ulong p)
    {
        ulong x = 1 % p;
        for (var bit = 31 - BitOperations.LeadingZeroCount(exponent | 1); bit >= 0; bit--)
        {
            x = x * x % p;
            if (((exponent >> bit) & 1) != 0)
            {
                x <<= 1;
                if (x >= p)
                {
                    x -= p;
                }
            }
        }

        return x;
    }

    /// <summary>Returns the odd primes <c>q</c> with <c>q^2 &lt;= bound</c>, which are the sieving primes of every segment.</summary>
    private static int[] OddPrimesUpToSquareRoot(int bound)
    {
        var limit = (int)Math.Sqrt(bound) + 1;
        var composite = new bool[limit + 1];
        var primes = new List<int>();
        for (var q = 3; q <= limit; q += 2)
        {
            if (composite[q])
            {
                continue;
            }

            primes.Add(q);
            for (long j = (long)q * q; j <= limit; j += 2L * q)
            {
                composite[j] = true;
            }
        }

        return [.. primes];
    }

    /// <summary>
    /// Marks the composites among the odd numbers <c>lo, lo + 2, ...</c> (one flag per number, <c>lo</c> odd) by the
    /// odd multiples of the sieving primes, starting at <c>q^2</c> so that a prime is never marked.
    /// </summary>
    private static void SieveSegment(Span<bool> composite, long lo, int[] basePrimes)
    {
        composite.Clear();
        var hi = lo + 2L * composite.Length;
        foreach (var q in basePrimes)
        {
            var square = (long)q * q;
            if (square >= hi)
            {
                break;
            }

            // First odd multiple of q that is at least max(lo, q^2): an odd multiple q * m has m odd.
            var m = Math.Max(square, (lo + q - 1) / q * q);
            if ((m & 1) == 0)
            {
                m += q;
            }

            for (var index = (int)((m - lo) / 2); index < composite.Length; index += q)
            {
                composite[index] = true;
            }
        }
    }
}
