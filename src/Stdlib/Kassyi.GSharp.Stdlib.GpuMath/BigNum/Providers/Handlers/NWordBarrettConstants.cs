namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The normalized modulus <c>M</c> and the reciprocal <c>r</c> of an n-word Barrett reduction (#2132); it owns both
/// buffers.
/// </summary>
internal sealed class NWordBarrettConstants : IDisposable
{
    private readonly GpuBigUInt _modulus;
    private readonly GpuBigUInt _reciprocal;

    /// <summary>Takes the two buffers; the caller no longer disposes them.</summary>
    /// <param name="modulus"><c>M = modulus &lt;&lt; lz</c> in <c>n</c> words, with the top bit set.</param>
    /// <param name="reciprocal"><c>r = floor(β^(2n) / M)</c> in <c>n + 1</c> words, <c>β = 2^32</c>.</param>
    /// <param name="leadingZeroBits"><c>lz</c>: the leading zero bits of the modulus in its <c>n</c> words.</param>
    public NWordBarrettConstants(
        [TakesOwnership] GpuBigUInt modulus, [TakesOwnership] GpuBigUInt reciprocal, int leadingZeroBits)
    {
        _modulus = modulus;
        _reciprocal = reciprocal;
        LeadingZeroBits = leadingZeroBits;
    }

    /// <summary><c>M = modulus &lt;&lt; lz</c> in <c>n</c> words, with the top bit set.</summary>
    public GpuBigUInt Modulus => _modulus;

    /// <summary><c>r = floor(β^(2n) / M)</c> in <c>n + 1</c> words, <c>β = 2^32</c>.</summary>
    public GpuBigUInt Reciprocal => _reciprocal;

    /// <summary><c>lz</c>: the leading zero bits of the modulus in its <c>n</c> words.</summary>
    public int LeadingZeroBits { get; }

    /// <summary>Frees both buffers.</summary>
    public void Dispose()
    {
        _reciprocal.Dispose();
        _modulus.Dispose();
    }
}
