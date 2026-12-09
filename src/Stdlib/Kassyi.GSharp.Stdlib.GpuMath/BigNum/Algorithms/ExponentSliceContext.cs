namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Encapsulates a windowed slice of an exponent buffer for chunked modular exponentiation.
/// </summary>
/// <remarks>
/// The walk covers the words <c>0</c> to <see cref="TopWord"/> and, within <see cref="TopWord"/>, the bits <c>0</c>
/// to <see cref="TopBit"/>: the bits above the top set bit of the exponent are not visited. The launch whose
/// <see cref="EndWord"/> is <c>TopWord + 1</c> is the last one. The exponent 0 has <see cref="TopWord"/> and
/// <see cref="TopBit"/> -1: no word is walked or read, and the one launch has an <see cref="EndWord"/> of 0.
/// </remarks>
public struct ExponentSliceContext
{
    /// <summary>Exponent word buffer, lowest word first.</summary>
    public uint[] Words;
    /// <summary>The index of the highest non-zero word of the exponent; -1 for the exponent 0.</summary>
    public int TopWord;
    /// <summary>
    /// The index (0 to 31) of the highest set bit within <see cref="TopWord"/>, or -1 for the exponent 0, whose walk is
    /// empty.
    /// </summary>
    public int TopBit;
    /// <summary>Starting word index for exponentiation.</summary>
    public int StartWord;
    /// <summary>Ending word index for exponentiation.</summary>
    public int EndWord;
}
