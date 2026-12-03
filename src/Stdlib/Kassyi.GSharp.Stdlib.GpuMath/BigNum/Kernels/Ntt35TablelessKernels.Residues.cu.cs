// ReSharper disable All

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

/// <summary>
/// Launch forms of the tableless row kernels that transform the three prime residues of an operand in one launch: the
/// blocks of grid row <c>BlockIndex.Y</c> work on prime <c>Y + 1</c>.
/// </summary>
public static partial class Ntt35TablelessKernels
{
    /// <summary>The row-pass arguments of the three primes, in the order of the primes.</summary>
    public struct NttTablelessRowResiduesContext
    {
        public NttTablelessRowContext Residue1;
        public NttTablelessRowContext Residue2;
        public NttTablelessRowContext Residue3;
    }

    /// <summary>The fused middle-pass arguments of the three primes, in the order of the primes.</summary>
    public struct NttFusedMiddleSquareResiduesContext
    {
        public NttFusedMiddleSquareContext Residue1;
        public NttFusedMiddleSquareContext Residue2;
        public NttFusedMiddleSquareContext Residue3;
    }

    /// <summary>The fused middle-pass arguments of a product for the three primes, in the order of the primes.</summary>
    public struct NttFusedMiddleMultiplyResiduesContext
    {
        public NttFusedMiddleMultiplyContext Residue1;
        public NttFusedMiddleMultiplyContext Residue2;
        public NttFusedMiddleMultiplyContext Residue3;
    }

    /// <summary>
    /// Runs <see cref="ExecuteNttTablelessSharedRow"/> for prime <c>BlockIndex.Y + 1</c>; launch with a grid of 3 rows.
    /// </summary>
    [GpuKernel]
    public static void MultiplyNttTablelessSharedRowResiduesKernel(NttTablelessRowResiduesContext ctx)
    {
        NttTablelessRowContext args = ctx.Residue1;
        if (BlockIndex.Y == 1)
        {
            args = ctx.Residue2;
        }
        else if (BlockIndex.Y == 2)
        {
            args = ctx.Residue3;
        }

        ExecuteNttTablelessSharedRow(args);
    }

    /// <summary>
    /// Runs <see cref="ExecuteNttFusedMiddleSquareRow"/> for prime <c>BlockIndex.Y + 1</c>; launch with a grid of 3 rows.
    /// </summary>
    [GpuKernel]
    public static void MultiplyNttFusedMiddleSquareRowResiduesKernel(NttFusedMiddleSquareResiduesContext ctx)
    {
        NttFusedMiddleSquareContext args = ctx.Residue1;
        if (BlockIndex.Y == 1)
        {
            args = ctx.Residue2;
        }
        else if (BlockIndex.Y == 2)
        {
            args = ctx.Residue3;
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
        NttFusedMiddleMultiplyContext args = ctx.Residue1;
        if (BlockIndex.Y == 1)
        {
            args = ctx.Residue2;
        }
        else if (BlockIndex.Y == 2)
        {
            args = ctx.Residue3;
        }

        ExecuteNttFusedMiddleMultiplyRow(args);
    }
}
