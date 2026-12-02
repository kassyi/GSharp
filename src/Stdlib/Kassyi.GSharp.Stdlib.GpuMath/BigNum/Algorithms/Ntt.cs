namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Context parameters for NTT-related operations in Fermat sequences.
/// </summary>
public struct Ntt
{
    /// <summary>The power-of-two transformation length of the transform.</summary>
    public int TransformLength;
    /// <summary>
    /// The number of residue columns (primes) that each transform of a Newton-Raphson mega-kernel runs in one pass:
    /// 2 for the dual-prime products.
    /// </summary>
    public int ResidueCount;
    /// <summary><c>1 / TransformLength</c> modulo the first NTT prime, the scale of the inverse transform.</summary>
    public uint InverseLength1;
    /// <summary><c>1 / TransformLength</c> modulo the second NTT prime, the scale of the inverse transform.</summary>
    public uint InverseLength2;
    /// <summary>The scratch buffer context for intermediate convolutions.</summary>
    public BufferContext Buffers;
    /// <summary>The precomputed roots of unity and twiddle factor context.</summary>
    public TwiddleFactorContext TwiddleFactors;
}
