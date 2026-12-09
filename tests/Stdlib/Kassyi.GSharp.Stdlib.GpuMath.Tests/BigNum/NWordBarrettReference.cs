namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// A <see cref="BigInteger"/> model of one n-word Barrett reduction (#2132) that cuts at the same word offsets as the
/// device code, so a test can compare every intermediate value and not only the final remainder.
/// </summary>
/// <remarks>
/// With <c>β = 2^32</c>, <c>M = modulus &lt;&lt; lz</c> (top bit set in <c>n</c> words) and
/// <c>r = floor(β^(2n) / M)</c> (<c>n + 1</c> words), a value <c>a &lt; M·β^n</c> is reduced in these cuts:
/// <list type="bullet">
/// <item><description><c>h</c>: the top <c>n + 1</c> words of the <c>2n</c>-word <c>a</c>, that is
/// <c>a >> (32·(n - 1))</c>.</description></item>
/// <item><description><c>q</c>: the words <c>n + 1</c> and up of <c>h·r</c>, that is
/// <c>(h·r) >> (32·(n + 1))</c>.</description></item>
/// <item><description><c>remainder</c>: <c>a - q·M</c> before any correction; it is
/// <c>(a mod M) + deficit·M</c>.</description></item>
/// </list>
/// </remarks>
internal static class NWordBarrettReference
{
    internal const int BitsPerWord = 32;

    /// <summary>The intermediate values of one reduction.</summary>
    /// <param name="H">The top <c>n + 1</c> words of <c>a</c>.</param>
    /// <param name="Product">The product <c>h·r</c>.</param>
    /// <param name="Quotient">The estimate <c>q</c> of <c>floor(a / M)</c>.</param>
    /// <param name="Remainder"><c>a - q·M</c>, before the correction.</param>
    /// <param name="Deficit"><c>floor(a / M) - q</c>: how many times the correction subtracts <c>M</c>.</param>
    internal readonly record struct Result(
        BigInteger H, BigInteger Product, BigInteger Quotient, BigInteger Remainder, int Deficit);

    /// <summary>The leading zero bits of <paramref name="modulus"/> in <paramref name="words"/> words.</summary>
    internal static int LeadingZeroBits(BigInteger modulus, int words) =>
        words * BitsPerWord - (int)modulus.GetBitLength();

    /// <summary>The normalized modulus <c>M</c> of a modulus of <paramref name="words"/> words.</summary>
    internal static BigInteger NormalizedModulus(BigInteger modulus, int words) =>
        modulus << LeadingZeroBits(modulus, words);

    /// <summary><c>r = floor(β^(2n) / M)</c> for the normalized modulus <paramref name="normalized"/>.</summary>
    internal static BigInteger Reciprocal(BigInteger normalized, int words) =>
        (BigInteger.One << (2 * words * BitsPerWord)) / normalized;

    /// <summary>Reduces <paramref name="a"/>, which must be below <c>M·β^n</c>.</summary>
    /// <param name="a">The value, at most <c>2n</c> words.</param>
    /// <param name="normalized">The normalized modulus <c>M</c> in <paramref name="words"/> words.</param>
    /// <param name="reciprocal">The reciprocal <c>r</c>.</param>
    /// <param name="words">The word count <c>n</c> of the modulus.</param>
    internal static Result Reduce(BigInteger a, BigInteger normalized, BigInteger reciprocal, int words)
    {
        if (a.Sign < 0 || a >= normalized << (words * BitsPerWord))
        {
            throw new ArgumentOutOfRangeException(nameof(a), "The model needs 0 <= a < M * beta^n.");
        }

        var h = a >> ((words - 1) * BitsPerWord);
        var product = h * reciprocal;
        var quotient = product >> ((words + 1) * BitsPerWord);
        var remainder = a - quotient * normalized;
        var deficit = (int)(a / normalized - quotient);
        return new Result(h, product, quotient, remainder, deficit);
    }
}
