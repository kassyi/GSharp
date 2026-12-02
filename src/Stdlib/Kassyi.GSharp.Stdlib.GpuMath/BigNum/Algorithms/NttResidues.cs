namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Holds the NTT residue columns of one operand in transform order, one column per prime, in one array.
/// </summary>
public struct NttResidues
{
    /// <summary>
    /// The residue columns back to back: with a transform of <c>M</c> points, column <c>k</c> (prime <c>k + 1</c>)
    /// is the range <c>[k * M, (k + 1) * M)</c>.
    /// </summary>
    public uint[]? Words;
}
