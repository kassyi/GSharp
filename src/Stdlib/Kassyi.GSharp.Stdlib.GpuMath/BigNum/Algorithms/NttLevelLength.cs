namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// The length at which one NTT product runs, when it is shorter than the length of the twiddle table of the context.
/// </summary>
/// <remarks>
/// A table of length <c>Mt</c> holds the powers <c>w^j</c> of a primitive <c>Mt</c>-th root, so <c>w^(2^k)</c> is a
/// primitive <c>(Mt / 2^k)</c>-th root and a transform of length <c>L = Mt / 2^k</c> reads the same table at every
/// <c>2^k</c>-th entry: <see cref="TwiddleShift"/> is that <c>k</c>. The columns of residues stay <see cref="Length"/>
/// words apart; only the scale of the inverse transform changes with the length.
/// </remarks>
public struct NttLevelLength
{
    /// <summary>The power-of-two length <c>L</c> of the transform and of each residue column.</summary>
    public int Length;
    /// <summary><c>log2(table length / Length)</c>: every twiddle index is shifted left by this much.</summary>
    public int TwiddleShift;
    /// <summary><c>1 / Length</c> modulo the first NTT prime, the scale of the inverse transform.</summary>
    public uint InverseLength1;
    /// <summary><c>1 / Length</c> modulo the second NTT prime, the scale of the inverse transform.</summary>
    public uint InverseLength2;
    /// <summary>
    /// <c>1 / Length</c> modulo the third NTT prime, the scale of the inverse transform; read only by the
    /// three-prime products.
    /// </summary>
    public uint InverseLength3;
}
