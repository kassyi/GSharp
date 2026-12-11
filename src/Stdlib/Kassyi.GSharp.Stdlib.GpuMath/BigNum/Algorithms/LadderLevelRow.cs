namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// One row of the level table of the inverse square root ladder, read into registers: the word counts, offsets and
/// shifts of a level and the transform length it runs at.
/// </summary>
/// <remarks>
/// The fields are the 14 words of a row of <see cref="NewtonRaphsonContext.LadderLevels"/>; the schedule that fills the
/// table documents each of them.
/// </remarks>
public struct LadderLevelRow
{
    /// <summary>The words <c>p</c> of the value that the level produces.</summary>
    public int P;
    /// <summary>The words <c>q</c> of the value that the level takes from the level below.</summary>
    public int Q;
    /// <summary>The words of the correction <c>D</c>.</summary>
    public int Dw;
    /// <summary>The words of the truncated operand <c>A_k</c>.</summary>
    public int AWords;
    /// <summary>The index of the first word of the operand that <c>A_k</c> takes.</summary>
    public int AFirstWord;
    /// <summary>The index of the first word of the square that <c>S</c> takes.</summary>
    public int SFirstWord;
    /// <summary>The transform length of the level and its twiddle shift and inverse scales.</summary>
    public NttLevelLength Length;
    /// <summary>The bit of the constant that the product is subtracted from.</summary>
    public int OneBit;
    /// <summary>The shift that turns the residual into <c>D</c>.</summary>
    public int DShiftBits;
    /// <summary>The shift that turns <c>Y_q * D</c> into the correction of <c>Y</c>.</summary>
    public int DyShiftBits;
}
