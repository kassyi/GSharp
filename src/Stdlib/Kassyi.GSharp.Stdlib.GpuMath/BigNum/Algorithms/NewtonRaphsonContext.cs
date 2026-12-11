namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Common execution state for iterative Newton-Raphson and NTT-based MegaKernels.
/// </summary>
public struct NewtonRaphsonContext
{
    /// <summary>Input and output operand buffers.</summary>
    public OperandContext Operands;
    /// <summary>Dimension metadata for precision and word sizes.</summary>
    public DimensionContext Dimensions;
    /// <summary>NTT transformation context.</summary>
    public Ntt Ntt;
    /// <summary>State scratch buffers for intermediate iterations.</summary>
    public WorkspaceStateContext Workspace;
    /// <summary>Carry accumulation buffer.</summary>
    public long[]? CarryBuffer;
    /// <summary>
    /// The workspace's correction status words: the final correction adds 1 to the failure count in word 0 and writes
    /// its code to word 1 when it does not converge, and the host reports a new count at the next read of the stream.
    /// </summary>
    public uint[]? CorrectionStatus;
    /// <summary>
    /// The level table of the inverse square root ladder: a header of 16 words (the level count, the final shift and
    /// the flags), then 16 words per level. Null for every kernel but the ladder.
    /// </summary>
    public uint[]? LadderLevels;
    /// <summary>
    /// Receives the seed and the <c>Y</c> of every level of the inverse square root ladder when it is not null; the
    /// host binds it only for a test.
    /// </summary>
    public uint[]? LadderTrace;
}
