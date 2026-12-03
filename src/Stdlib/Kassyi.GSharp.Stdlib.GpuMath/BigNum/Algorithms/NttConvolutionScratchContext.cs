namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Encapsulates the NTT convolution (two or three primes) and CRT carry-resolution scratch buffers.
/// </summary>
public struct NttConvolutionScratchContext
{
    /// <summary>
    /// Working residues for the freshly transformed operand, pointwise product, and inverse transform.
    /// </summary>
    public NttResidues Product;
    /// <summary>First kept operand transform reused across products (for example <c>x̂</c> or <c>x̂Sq</c>).</summary>
    public NttResidues Kept1;
    /// <summary>
    /// Second kept operand transform reused across iterations (for example <c>â</c>, <c>b̂</c>, or <c>R̂</c>).
    /// </summary>
    public NttResidues Kept2;
    /// <summary>
    /// Third kept operand transform used only by ModPow (<c>Q̂</c>); empty for InverseSqrt and Reciprocal.
    /// </summary>
    public NttResidues Kept3;
    /// <summary>General temporary buffer.</summary>
    public uint[] TmpBuf;
    /// <summary>
    /// Uncarried lower word accumulator: bits 0 to 31 of a coefficient (bits 0 to 31 of the 64-bit value of a
    /// two-prime product).
    /// </summary>
    public uint[] UncarriedLow;
    /// <summary>
    /// Uncarried middle word accumulator: bits 32 to 63 of a coefficient; used only by the three-prime products of
    /// 32-bit digits and empty for the two-prime products.
    /// </summary>
    public uint[]? UncarriedMid;
    /// <summary>
    /// Uncarried upper word accumulator: bits 32 to 63 of the 64-bit value of a two-prime product, bits 64 to 95 of a
    /// coefficient of a three-prime product.
    /// </summary>
    public uint[] UncarriedHigh;
    /// <summary>Block-level carry propagation array.</summary>
    public uint[] BlockCarries;
}
