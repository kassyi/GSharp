namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// The device numbers that an inverse square root mega-kernel uses as scratch, in the roles of
/// <see cref="GpuBigIntSqrtKernels.AotContexts.IterationScratch"/> and of its carry word.
/// </summary>
internal readonly record struct SqrtScratch(
    GpuBigUInt XSquared,
    GpuBigUInt AxSquared,
    GpuBigUInt Diff,
    GpuBigUInt NextXUnshifted,
    GpuBigUInt NextXShifted,
    GpuBigUInt CarryBuffer);
