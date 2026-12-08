// ReSharper disable All

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

using static NttPrimeArithmetic;

/// <summary>
/// Launch forms of the tableless row kernels that transform the three prime residues of an operand in one launch: the
/// blocks of grid row <c>BlockIndex.Y</c> work on prime <c>Y + 1</c>.
/// </summary>
/// <remarks>
/// The contexts list the buffers and roots of the three primes side by side, and the kernels pick the values of one
/// prime by field, so that no whole per-prime context is copied. The modulus of a prime is the constant of
/// <see cref="NttPrimeArithmetic"/>.
/// </remarks>
// The selection of the prime is written out in each kernel: device functions that pick one of three buffers, values
// or moduli by grid row (an out parameter for a buffer, as a device function cannot return an array) raised the fused
// square kernel from 40 to 48 registers per thread, which cost a block per multiprocessor.
public static partial class Ntt35TablelessKernels
{
    /// <summary>The row-pass arguments of the three primes, in the order of the primes.</summary>
    public struct NttTablelessRowResiduesContext
    {
        public uint[] InputBuffer1;
        public uint[] InputBuffer2;
        public uint[] InputBuffer3;
        public uint[] OutputBuffer1;
        public uint[] OutputBuffer2;
        public uint[] OutputBuffer3;
        public uint RowRoot1;
        public uint RowRoot2;
        public uint RowRoot3;
        public uint RootM1;
        public uint RootM2;
        public uint RootM3;
        public bool ApplyTwiddleAfter;
        public int MaxBlocks;
        public int CurrentL;
    }

    /// <summary>The fused middle-pass arguments of the three primes, in the order of the primes.</summary>
    public struct NttFusedMiddleSquareResiduesContext
    {
        public uint[] InputBuffer1;
        public uint[] InputBuffer2;
        public uint[] InputBuffer3;
        public uint[] OutputBuffer1;
        public uint[] OutputBuffer2;
        public uint[] OutputBuffer3;
        public uint RowForwardRoot1;
        public uint RowForwardRoot2;
        public uint RowForwardRoot3;
        public uint InverseRootM1;
        public uint InverseRootM2;
        public uint InverseRootM3;
        public bool ApplyTwiddleAfter;
        public int MaxBlocks;
        public int CurrentL;
    }

    /// <summary>The fused middle-pass arguments of a product of the three primes, in the order of the primes.</summary>
    public struct NttFusedMiddleMultiplyResiduesContext
    {
        public uint[] InputBuffer1;
        public uint[] InputBuffer2;
        public uint[] InputBuffer3;
        public uint[] OutputBuffer1;
        public uint[] OutputBuffer2;
        public uint[] OutputBuffer3;

        [GpuReadOnly]
        public uint[] RightTransformed1;

        [GpuReadOnly]
        public uint[] RightTransformed2;

        [GpuReadOnly]
        public uint[] RightTransformed3;

        public uint RowForwardRoot1;
        public uint RowForwardRoot2;
        public uint RowForwardRoot3;
        public uint InverseRootM1;
        public uint InverseRootM2;
        public uint InverseRootM3;
        public bool ApplyTwiddleAfter;
        public int MaxBlocks;
        public int CurrentL;
    }

    /// <summary>
    /// Runs <see cref="ExecuteNttTablelessSharedRow"/> for prime <c>BlockIndex.Y + 1</c>; launch with a grid of 3 rows.
    /// </summary>
    [GpuKernel]
    public static void MultiplyNttTablelessSharedRowResiduesKernel(NttTablelessRowResiduesContext ctx)
    {
        var args = new NttTablelessRowContext
        {
            InputBuffer = ctx.InputBuffer1,
            OutputBuffer = ctx.OutputBuffer1,
            RowRoot = ctx.RowRoot1,
            RootM = ctx.RootM1,
            P = Prime1,
            Pm = BarrettMagic1,
            ApplyTwiddleAfter = ctx.ApplyTwiddleAfter,
            MaxBlocks = ctx.MaxBlocks,
            CurrentL = ctx.CurrentL
        };
        if (BlockIndex.Y == 1)
        {
            args.InputBuffer = ctx.InputBuffer2;
            args.OutputBuffer = ctx.OutputBuffer2;
            args.RowRoot = ctx.RowRoot2;
            args.RootM = ctx.RootM2;
            args.P = Prime2;
            args.Pm = BarrettMagic2;
        }
        else if (BlockIndex.Y == 2)
        {
            args.InputBuffer = ctx.InputBuffer3;
            args.OutputBuffer = ctx.OutputBuffer3;
            args.RowRoot = ctx.RowRoot3;
            args.RootM = ctx.RootM3;
            args.P = Prime3;
            args.Pm = BarrettMagic3;
        }

        ExecuteNttTablelessSharedRow(args);
    }

    /// <summary>
    /// Runs <see cref="ExecuteNttFusedMiddleSquareRow"/> for prime <c>BlockIndex.Y + 1</c>; launch with a grid of 3
    /// rows.
    /// </summary>
    [GpuKernel]
    public static void MultiplyNttFusedMiddleSquareRowResiduesKernel(NttFusedMiddleSquareResiduesContext ctx)
    {
        var args = new NttFusedMiddleSquareContext
        {
            InputBuffer = ctx.InputBuffer1,
            OutputBuffer = ctx.OutputBuffer1,
            RowForwardRoot = ctx.RowForwardRoot1,
            InverseRootM = ctx.InverseRootM1,
            P = Prime1,
            Pm = BarrettMagic1,
            ApplyTwiddleAfter = ctx.ApplyTwiddleAfter,
            MaxBlocks = ctx.MaxBlocks,
            CurrentL = ctx.CurrentL
        };
        if (BlockIndex.Y == 1)
        {
            args.InputBuffer = ctx.InputBuffer2;
            args.OutputBuffer = ctx.OutputBuffer2;
            args.RowForwardRoot = ctx.RowForwardRoot2;
            args.InverseRootM = ctx.InverseRootM2;
            args.P = Prime2;
            args.Pm = BarrettMagic2;
        }
        else if (BlockIndex.Y == 2)
        {
            args.InputBuffer = ctx.InputBuffer3;
            args.OutputBuffer = ctx.OutputBuffer3;
            args.RowForwardRoot = ctx.RowForwardRoot3;
            args.InverseRootM = ctx.InverseRootM3;
            args.P = Prime3;
            args.Pm = BarrettMagic3;
        }

        ExecuteNttFusedMiddleSquareRow(args);
    }

    /// <summary>
    /// Runs <see cref="ExecuteNttFusedMiddleMultiplyRow"/> for prime <c>BlockIndex.Y + 1</c>; launch with a grid of 3
    /// rows.
    /// </summary>
    [GpuKernel]
    public static void MultiplyNttFusedMiddleMultiplyRowResiduesKernel(NttFusedMiddleMultiplyResiduesContext ctx)
    {
        var args = new NttFusedMiddleMultiplyContext
        {
            InputBuffer = ctx.InputBuffer1,
            OutputBuffer = ctx.OutputBuffer1,
            RightTransformed = ctx.RightTransformed1,
            RowForwardRoot = ctx.RowForwardRoot1,
            InverseRootM = ctx.InverseRootM1,
            P = Prime1,
            Pm = BarrettMagic1,
            ApplyTwiddleAfter = ctx.ApplyTwiddleAfter,
            MaxBlocks = ctx.MaxBlocks,
            CurrentL = ctx.CurrentL
        };
        if (BlockIndex.Y == 1)
        {
            args.InputBuffer = ctx.InputBuffer2;
            args.OutputBuffer = ctx.OutputBuffer2;
            args.RightTransformed = ctx.RightTransformed2;
            args.RowForwardRoot = ctx.RowForwardRoot2;
            args.InverseRootM = ctx.InverseRootM2;
            args.P = Prime2;
            args.Pm = BarrettMagic2;
        }
        else if (BlockIndex.Y == 2)
        {
            args.InputBuffer = ctx.InputBuffer3;
            args.OutputBuffer = ctx.OutputBuffer3;
            args.RightTransformed = ctx.RightTransformed3;
            args.RowForwardRoot = ctx.RowForwardRoot3;
            args.InverseRootM = ctx.InverseRootM3;
            args.P = Prime3;
            args.Pm = BarrettMagic3;
        }

        ExecuteNttFusedMiddleMultiplyRow(args);
    }
}
