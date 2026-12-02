namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Encapsulates precomputed forward and inverse NTT twiddle factors for multi-prime moduli.
/// </summary>
public struct TwiddleFactorContext
{
    /// <summary>
    /// Forward NTT twiddle factors, one table of <c>M</c> words per prime back to back: the table of prime
    /// <c>k + 1</c> is the range <c>[k * M, (k + 1) * M)</c>.
    /// </summary>
    [GpuReadOnly] public uint[] Forward;
    /// <summary>Inverse NTT twiddle factors, in the layout of <see cref="Forward"/>.</summary>
    [GpuReadOnly] public uint[] Inverse;
}
