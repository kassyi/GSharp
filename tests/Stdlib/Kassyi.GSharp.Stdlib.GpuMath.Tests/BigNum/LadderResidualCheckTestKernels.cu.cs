using System.Diagnostics.CodeAnalysis;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// [WHY] This file stays out of Kernels/ for the reason given in NttLevelProductTestKernels: it calls an internal device
// function of GpuMath
[SkipSnapshotConsistency("Tested in LadderResidualCheckTests")]
[ExcludeFromCodeCoverage]
public static partial class LadderResidualCheckTestKernels
{
    /// <summary>
    /// The residual check of one ladder level on the <paramref name="residualWords"/> words of
    /// <paramref name="residual"/>, run by the threads of one block.
    /// </summary>
    [GpuKernel]
    public static void ReportResidualKernel(uint[] residual, uint[] status, int residualWords, int windowEnd)
    {
        GpuBigIntSqrtKernels.ReportLadderResidualOutOfRange(residual, residualWords, windowEnd, status);
    }
}
