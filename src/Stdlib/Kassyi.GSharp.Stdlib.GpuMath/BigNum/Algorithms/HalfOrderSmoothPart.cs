using System.Collections.Concurrent;
using System.Numerics;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Computes <c>L(E)</c>, the part of <c>M = (N - 1) / 2 = 2^(2E) - 2^(E-1) + 5</c> made of the primes up to
/// <see cref="PrimeBound"/>: <c>L = prod p^v_p(M)</c> over the primes <c>p &lt;= 2^24</c>, for <c>N = N(E)</c>.
/// </summary>
/// <remarks>
/// <para>
/// When <c>N</c> is prime, <c>Z_N^* / {+-1}</c> is cyclic of order <c>M</c>, and raising to <c>L</c> maps it onto a
/// group whose order has no prime factor up to <see cref="PrimeBound"/>. <see cref="PietrzakProofVerifier"/> uses that
/// to refuse a composite verdict that a prover reached by claiming a residue off by an element of such a small order.
/// </para>
/// <para>
/// <c>M</c> is never built: for each prime <c>p</c>, <c>M mod p = 4x^2 - x + 5</c> with <c>x = 2^(E-1) mod p</c>, which
/// fits 64-bit arithmetic because <c>p &lt; 2^24</c>. Only a prime that divides <c>M</c> (a few per exponent) gets the
/// <see cref="BigInteger"/> valuation loop.
/// </para>
/// </remarks>
internal static class HalfOrderSmoothPart
{
    /// <summary>The primes <c>p</c> with <c>p &lt;= PrimeBound</c> are divided out of <c>M</c>.</summary>
    public const int PrimeBound = 1 << 24;

    private static readonly Lazy<int[]> s_primes = new(SievePrimes);

    private static readonly ConcurrentDictionary<int, BigInteger> s_cache = new();

    /// <summary>Returns <c>L</c> for <c>N(E)</c>; the result is cached per exponent.</summary>
    /// <param name="e">The exponent <c>E</c>, at least 1.</param>
    /// <returns>The product of the prime powers of <c>(N - 1) / 2</c> over the primes up to <see cref="PrimeBound"/>.</returns>
    public static BigInteger Of(int e)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(e, 1);
        return s_cache.GetOrAdd(e, Compute);
    }

    private static BigInteger Compute(int e)
    {
        var exponent = (uint)(e - 1);
        var result = BigInteger.One;
        foreach (var prime in s_primes.Value)
        {
            var p = (ulong)prime;
            var x = PowerOfTwoModulo(exponent, p);

            // M mod p = 4x^2 - x + 5, written with non-negative terms: (4x mod p) * x < 2^48.
            if (((4 * x % p * x) + 5 + (p - x)) % p != 0)
            {
                continue;
            }

            // Largest power of p that divides M. M > 0, so p^j exceeds M and the loop ends.
            BigInteger power = p;
            while (true)
            {
                var next = power * p;
                var xMod = BigInteger.ModPow(2, exponent, next);
                if (((4 * xMod * xMod) - xMod + 5) % next != 0)
                {
                    break;
                }

                power = next;
            }

            result *= power;
        }

        return result;
    }

    /// <summary>Returns <c>2^exponent mod p</c> for a prime <c>p</c> below 2^32, reading the exponent bits from the top.</summary>
    private static ulong PowerOfTwoModulo(uint exponent, ulong p)
    {
        ulong x = 1;
        for (var bit = 31 - System.Numerics.BitOperations.LeadingZeroCount(exponent | 1); bit >= 0; bit--)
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

    /// <summary>Returns the primes up to <see cref="PrimeBound"/> in increasing order (a sieve over the odd numbers).</summary>
    private static int[] SievePrimes()
    {
        // Index i stands for the odd number 2i + 1.
        var composite = new bool[PrimeBound / 2];
        for (var i = 1; (2 * i + 1) * (2 * i + 1) < PrimeBound; i++)
        {
            if (composite[i])
            {
                continue;
            }

            var p = 2 * i + 1;
            for (var j = p * p / 2; j < composite.Length; j += p)
            {
                composite[j] = true;
            }
        }

        var count = 1;
        for (var i = 1; i < composite.Length; i++)
        {
            if (!composite[i])
            {
                count++;
            }
        }

        var primes = new int[count];
        primes[0] = 2;
        var next = 1;
        for (var i = 1; i < composite.Length; i++)
        {
            if (!composite[i])
            {
                primes[next++] = 2 * i + 1;
            }
        }

        return primes;
    }
}
