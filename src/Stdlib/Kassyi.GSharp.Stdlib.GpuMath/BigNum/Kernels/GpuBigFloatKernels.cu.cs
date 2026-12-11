namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

using Core;

// Reference/Inspiration: stillwater-sc/universal (Mathematical concepts)

[SkipSnapshotConsistency("Tested in separate suites or WIP")]
[ExcludeFromCodeCoverage]
public static partial class GpuBigFloatKernels
{
    // The aligned sum of the big-float Add: ResultSig = BaseSig ± (ShiftedSig shifted right by WordShift words and
    // BitShift bits; a negative WordShift shifts it left). The provider passes the operand with the smaller exponent as
    // the base and shifts the one with the larger exponent onto it. SignScale 1 adds, -1 computes base - shifted, -2
    // shifted - base.
    public struct GpuBigFloatAddContext
    {
        [GpuReadOnly]
        public uint[] BaseSig;

        public int BaseWords;

        [GpuReadOnly]
        public uint[] ShiftedSig;

        public int ShiftedWords;
        public uint[] ResultSig;
        public int NumWords;
        public int WordShift;
        public int BitShift;
        public int SignScale;
    }

    [GpuKernel]
    public static void FloatAddAlignedKernel(GpuBigFloatAddContext ctx)
    {
        GpuBigIntKernels.DeviceAddSubAlignedParallel(
            ctx.BaseSig,
            ctx.BaseWords,
            ctx.ShiftedSig,
            ctx.ShiftedWords,
            ctx.ResultSig,
            ctx.NumWords,
            ctx.WordShift,
            ctx.BitShift,
            ctx.SignScale,
            syncThreads: false);
    }

    [GpuKernel]
    public static void FloatNormalizeKernel(
        [GpuReadOnly] uint[] valueSig, int valueWords,
        uint[] resultSig, int resultWords,
        int wordShift, int bitShift)
    {
        // Every result word is independent, so the whole grid strides over the words
        var stride = BlockDimension.X * GridDimension.X;

        for (int idx = BlockIndex.X * BlockDimension.X + ThreadIndex.X; idx < resultWords; idx += stride)
        {
            var srcIdxHi = idx - wordShift;
            var srcIdxLo = srcIdxHi - 1;

            var hi = (srcIdxHi >= 0 && srcIdxHi < valueWords) ? valueSig[srcIdxHi] : 0u;
            var lo = (srcIdxLo >= 0 && srcIdxLo < valueWords) ? valueSig[srcIdxLo] : 0u;

            if (bitShift == 0)
            {
                resultSig[idx] = hi;
            }
            else
            {
                resultSig[idx] = Gpu.FunnelShiftLeft(lo, hi, (uint)bitShift);
            }
        }
    }
}
