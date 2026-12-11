using System.Runtime.InteropServices;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// <see cref="BigInteger"/> references of the <see cref="FermatAlgorithm"/> tests, computed from the test's own data and
/// never read back from the code under test.
/// </summary>
/// <remarks>
/// Symbols: <c>N(E) = 2^(2E+1) - 2^E + 11</c>, <c>m = 2E + 1</c>, <c>c = 2^E - 11</c>.
/// </remarks>
internal static class FermatTestMath
{
    /// <summary>Returns <c>N(E) = 2^(2E+1) - 2^E + 11</c>.</summary>
    public static BigInteger ModulusOf(int e) => (BigInteger.One << (2 * e + 1)) - (BigInteger.One << e) + 11;

    /// <summary>Returns one fold <c>F(x) = (x mod 2^m) + floor(x / 2^m) * c</c>, written directly from its definition.</summary>
    public static BigInteger Fold(int e, BigInteger x)
    {
        var m = 2 * e + 1;
        var c = (BigInteger.One << e) - 11;
        return (x & ((BigInteger.One << m) - 1)) + (x >> m) * c;
    }

    /// <summary>Returns the state after <paramref name="k"/> squarings of <paramref name="base"/>: <c>a^(2^k) mod N</c>.</summary>
    public static BigInteger Squarings(int e, uint @base, long k) =>
        BigInteger.ModPow(@base, BigInteger.One << checked((int)k), ModulusOf(e));

    /// <summary>
    /// Returns the reference verdict and residues of a Fermat PRP test of <c>N(E)</c> to base <paramref name="base"/>:
    /// <c>a^(N-1) = 1 (mod N)</c>, and the low 64 bits of <c>a^(2^(2E+1) + 10) mod N</c> and of <c>a^(2^E) mod N</c>.
    /// </summary>
    public static (bool IsProbablePrime, ulong Residue64, ulong CheckResidue64) PrpReference(int e, uint @base)
    {
        var n = ModulusOf(e);
        var isProbablePrime = BigInteger.ModPow(@base, n - 1, n).IsOne;
        var residue = BigInteger.ModPow(@base, (BigInteger.One << (2 * e + 1)) + 10, n);
        var check = BigInteger.ModPow(@base, BigInteger.One << e, n);
        return (isProbablePrime, Low64(residue), Low64(check));
    }

    /// <summary>Returns the signed form <c>|x| = min(x, N - x)</c> of a residue below <c>N</c>.</summary>
    public static BigInteger Signed(BigInteger value, BigInteger modulus) => BigInteger.Min(value, modulus - value);

    /// <summary>Returns the low 64 bits of a non-negative value.</summary>
    public static ulong Low64(BigInteger value) => (ulong)(value & ulong.MaxValue);

    /// <summary>
    /// Returns <c>L(E)</c> for the public bound <c>2^28</c>: the part of <c>M = (N - 1) / 2 = 2^(2E) - 2^(E-1) + 5</c>
    /// made of the primes up to <c>2^28</c>. The values come from a trial division of <c>M</c> by every prime up to
    /// <c>2^28</c> done outside the code under test (Python, <c>M mod p</c> from two modular powers of 2), because the
    /// division takes seconds per exponent in a test.
    /// </summary>
    public static BigInteger SmoothPartOfHalfOrder(int e) =>
        s_smoothPartAtPublicBound.TryGetValue(e, out var value)
            ? BigInteger.Parse(value)
            : throw new ArgumentOutOfRangeException(nameof(e), e, "No oracle value of L(E) for this exponent.");

    /// <summary>
    /// Returns <c>L(E)</c> for a small <paramref name="bound"/> by trial division of <c>M</c> itself with
    /// <see cref="BigInteger"/>, so that it shares no step with the code under test.
    /// </summary>
    public static BigInteger SmoothPartOfHalfOrder(int e, int bound)
    {
        var remaining = (BigInteger.One << (2 * e)) - (BigInteger.One << (e - 1)) + 5;
        var smoothPart = BigInteger.One;
        var composite = new bool[bound + 1];
        for (var candidate = 2; candidate <= bound && !remaining.IsOne; candidate++)
        {
            if (composite[candidate])
            {
                continue;
            }

            for (long multiple = (long)candidate * candidate; multiple <= bound; multiple += candidate)
            {
                composite[multiple] = true;
            }

            while ((remaining % candidate).IsZero)
            {
                remaining /= candidate;
                smoothPart *= candidate;
            }
        }

        return smoothPart;
    }

    private static readonly Dictionary<int, string> s_smoothPartAtPublicBound = new()
    {
            { 1, "8" },
            { 2, "19" },
            { 3, "65" },
            { 4, "253" },
            { 5, "1013" },
            { 6, "4069" },
            { 7, "16325" },
            { 8, "65413" },
            { 9, "261893" },
            { 10, "1048069" },
            { 11, "4193285" },
            { 12, "16775173" },
            { 13, "67104773" },
            { 14, "268427269" },
            { 15, "1073725445" },
            { 16, "4294934533" },
            { 17, "17179803653" },
            { 18, "68719345669" },
            { 19, "274877644805" },
            { 20, "1099511103493" },
            { 21, "1" },
            { 22, "181" },
            { 23, "5" },
            { 24, "11" },
            { 25, "1125899890065413" },
            { 26, "4503599593816069" },
            { 27, "18014398442373125" },
            { 28, "1" },
            { 29, "281" },
            { 30, "1152921504069976069" },
            { 31, "5" },
            { 32, "4391869" },
            { 33, "3571" },
            { 34, "82489" },
            { 35, "4682568265" },
            { 36, "14344920387011" },
            { 37, "18889465931409861378053" },
            { 38, "58751495791" },
            { 39, "718175391895" },
            { 40, "3779136581" },
            { 41, "26339" },
            { 42, "6724589342029" },
            { 43, "149708323315" },
            { 44, "1114760236139" },
            { 45, "202660193401" },
            { 46, "1697" },
            { 47, "6236225" },
            { 48, "1673641" },
            { 49, "10524498917" },
            { 50, "43241046013" },
            { 51, "456245798905" },
            { 52, "1" },
            { 53, "1" },
            { 54, "893266517" },
            { 55, "238849048645" },
            { 56, "19" },
            { 57, "1" },
            { 58, "32670152719311104865627709" },
            { 59, "23242802087336874772055" },
            { 60, "22880735243039377" },
            { 61, "1759" },
            { 62, "27107477941" },
            { 63, "18005" },
            { 64, "254903" },
            { 87, "325" },
            { 94, "464100225290302403" },
            { 95, "327585064567265915" },
            { 157, "1380636993514943465818409" },
    };

    /// <summary>Returns a seeded random value in <c>[0, bound)</c>.</summary>
    public static BigInteger RandomBelow(Random random, BigInteger bound)
    {
        var bytes = new byte[bound.GetByteCount(isUnsigned: true) + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        return new BigInteger(bytes, isUnsigned: true) % bound;
    }

    /// <summary>Returns <paramref name="value"/> as <paramref name="words"/> little-endian 32-bit words.</summary>
    public static uint[] ToWords(BigInteger value, int words)
    {
        var bytes = new byte[words * 4];
        Assert.True(value.TryWriteBytes(bytes, out _, isUnsigned: true), $"{value} does not fit {words} words.");
        var result = new uint[words];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    /// <summary>Reads little-endian 32-bit words as an unsigned integer.</summary>
    public static BigInteger FromWords(ReadOnlySpan<uint> words) =>
        new(MemoryMarshal.AsBytes(words), isUnsigned: true, isBigEndian: false);
}

/// <summary>An <see cref="IProgress{T}"/> that runs its handler on the reporting thread, so that tests are deterministic.</summary>
internal sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
