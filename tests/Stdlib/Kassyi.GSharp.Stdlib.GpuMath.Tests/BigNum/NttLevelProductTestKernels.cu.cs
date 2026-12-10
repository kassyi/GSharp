using System.Diagnostics.CodeAnalysis;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Algorithms;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// [WHY] This file stays out of Kernels/: the generator snapshot of a kernel file there compiles the other kernel files
// of its folder in an assembly that cannot see the internal device functions of GpuMath, which this file calls
[SkipSnapshotConsistency("Tested in NttLevelProductTests")]
[ExcludeFromCodeCoverage]
public static partial class NttLevelProductTestKernels
{
    [GpuDeviceFunction]
    private static void ForceEmitNttResiduesForLevelTest(NttResidues residues)
    {
    }

    /// <summary>
    /// The product of <paramref name="opA"/> and the <paramref name="numWordsB"/> words of <paramref name="opB"/>
    /// from <paramref name="firstWordB"/> on, at the level given by the scalars, over the twiddle table of the context.
    /// </summary>
    [GpuKernel(Cooperative = true)]
    public static void LevelProductKernel(
        NewtonRaphsonContext core,
        uint[] opA,
        uint[] opB,
        uint[] result,
        int numWordsA,
        int firstWordB,
        int numWordsB,
        int numWordsResult,
        int levelLength,
        int twiddleShift,
        uint inverseLength1,
        uint inverseLength2,
        uint inverseLength3)
    {
        var level = new NttLevelLength
        {
            Length = levelLength,
            TwiddleShift = twiddleShift,
            InverseLength1 = inverseLength1,
            InverseLength2 = inverseLength2,
            InverseLength3 = inverseLength3
        };
        var nttScratch = core.Workspace.NttScratch;
        int chunkSize = BlockDimension.X;

        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, level, opA, 0, numWordsA, nttScratch.Kept1);
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, level, opB, firstWordB, numWordsB, nttScratch.Kept2);
        GpuBigIntDivRemKernels.ExecuteNttPointwiseResidues(
            core, levelLength, nttScratch.Kept1, nttScratch.Kept2, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttResiduesToWords32(
            core, level, nttScratch.Product, result, numWordsResult, chunkSize);
    }

    /// <summary>
    /// The level product of <see cref="LevelProductKernel"/>, where some threads sleep for about
    /// <paramref name="delaySteps"/> microseconds before the pointwise product: a thread that went on past the barrier
    /// after it without waiting for them would read residues that are not written yet.
    /// </summary>
    [GpuKernel(Cooperative = true)]
    public static void SkewedLevelProductKernel(
        NewtonRaphsonContext core,
        uint[] opA,
        uint[] opB,
        uint[] result,
        int numWordsA,
        int numWordsB,
        int numWordsResult,
        int levelLength,
        int twiddleShift,
        uint inverseLength1,
        uint inverseLength2,
        uint inverseLength3,
        int delaySteps)
    {
        var level = new NttLevelLength
        {
            Length = levelLength,
            TwiddleShift = twiddleShift,
            InverseLength1 = inverseLength1,
            InverseLength2 = inverseLength2,
            InverseLength3 = inverseLength3
        };
        var nttScratch = core.Workspace.NttScratch;
        int chunkSize = BlockDimension.X;

        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, level, opA, 0, numWordsA, nttScratch.Kept1);
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, level, opB, 0, numWordsB, nttScratch.Kept2);
        // One block: every warp but the first sleeps. Several blocks: every block but the first sleeps, so that block
        // 0 runs ahead of the others as a whole, past any barrier that waits only for its own threads.
        bool sleeps = GridDimension.X == 1 ? ThreadIndex.X >= 32 : BlockIndex.X != 0;
        if (sleeps)
        {
            for (int step = 0; step < delaySteps; step++)
            {
                Gpu.NanoSleep(1000u);
            }
        }

        GpuBigIntDivRemKernels.ExecuteNttPointwiseResidues(
            core, levelLength, nttScratch.Kept1, nttScratch.Kept2, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttResiduesToWords32(
            core, level, nttScratch.Product, result, numWordsResult, chunkSize);
    }

    /// <summary>
    /// The same product through the signatures that take no level, at the full length of the table of the context.
    /// </summary>
    [GpuKernel(Cooperative = true)]
    public static void FullLengthProductKernel(
        NewtonRaphsonContext core,
        uint[] opA,
        uint[] opB,
        uint[] result,
        int numWordsA,
        int numWordsB,
        int numWordsResult)
    {
        var nttScratch = core.Workspace.NttScratch;
        int chunkSize = BlockDimension.X;

        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, opA, numWordsA, nttScratch.Kept1);
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, opB, numWordsB, nttScratch.Kept2);
        GpuBigIntDivRemKernels.ExecuteNttPointwiseResidues(
            core, nttScratch.Kept1, nttScratch.Kept2, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttResiduesToWords32(
            core, nttScratch.Product, result, numWordsResult, chunkSize);
    }
}
