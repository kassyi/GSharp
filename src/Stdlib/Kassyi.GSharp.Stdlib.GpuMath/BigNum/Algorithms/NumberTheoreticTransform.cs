namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Execution arguments for NTT-related kernels.
/// </summary>
public struct NumberTheoreticTransform
{
    /// <summary>In-place transform buffer.</summary>
    public uint[] Buffer;
    /// <summary>Temporary scratch buffer.</summary>
    public uint[] TemporaryBuffer;

    /// <summary>Twiddle factor table.</summary>
    [GpuReadOnly]
    public uint[] Twiddle;

    /// <summary>2D NTT grid dimensions ($M, N_1, N_2$).</summary>
    public NttGridContext Grid;
    /// <summary>Prime modulus P.</summary>
    public uint P;
    /// <summary>Barrett reduction or multiplicative inverse parameter Pm.</summary>
    public ulong Pm;
    /// <summary>Indicates whether an inverse NTT is performed.</summary>
    public bool IsInverse;
    /// <summary>Indicates whether twiddle multiplication is applied before transform.</summary>
    public bool ApplyTwiddleBefore;
    /// <summary>Indicates whether twiddle multiplication is applied after transform.</summary>
    public bool ApplyTwiddleAfter;
    /// <summary>
    /// The number of residue columns that one pass transforms. 0 and 1 transform the single column of
    /// <see cref="Buffer"/> modulo <see cref="P"/>. 2 or more transform that many columns of <c>Grid.M</c> words back to
    /// back in <see cref="Buffer"/>, <see cref="TemporaryBuffer"/> and <see cref="Twiddle"/>, column <c>k</c> modulo the
    /// <c>k + 1</c>-th NTT prime (<see cref="P"/> and <see cref="Pm"/> are not read).
    /// </summary>
    public int ResidueCount;
    /// <summary>The maximum number of GPU blocks to dispatch.</summary>
    public int MaxBlocks;
    /// <summary>The current transform stage length L.</summary>
    public int CurrentL;
    /// <summary>
    /// 0 when the rows are contiguous: element <c>e</c> of row <c>r</c> is at <c>r * CurrentL + e</c>. Otherwise the
    /// rows are the columns of a row-major matrix with this many columns: element <c>e</c> of row <c>r</c> is at
    /// <c>r + e * ColumnStride</c>.
    /// </summary>
    public int ColumnStride;
    /// <summary>
    /// Every index into <see cref="Twiddle"/> is shifted left by this much: 0 when the table is the one of
    /// <c>Grid.M</c> points, <c>k</c> when it is the table of <c>Grid.M * 2^k</c> points (the powers <c>w^(2^k j)</c>
    /// of a primitive <c>Grid.M</c>-th root sit at every <c>2^k</c>-th entry). The shift applies to the whole index,
    /// the start of the residue column included; the data indices do not shift.
    /// </summary>
    public int TwiddleShift;
}
