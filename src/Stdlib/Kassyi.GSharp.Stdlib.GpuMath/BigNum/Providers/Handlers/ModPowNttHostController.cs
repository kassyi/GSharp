namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Encapsulates the host-orchestrated square-and-multiply algorithm loop for modular exponentiation,
/// using an optimized NTT-based Barrett Reduction by computing the modulus reciprocal exactly once.
/// </summary>
internal static class ModPowNttHostController
{
    public static void Execute(
        GpuBigUInt baseVal, GpuBigUInt exp, GpuBigUInt mod, GpuBigUInt resultBuffer,
        Action<ModPowIterationBuffers>? afterLaunches = null)
    {
        var workspace = baseVal.Workspace;
        var n = mod.NumWords;

        // 1. Precompute Reciprocal of Modulus (D)
        // One wait for the stream gives the bit length of the modulus and of the exponent: the walk over the exponent
        // stops at its top set bit, so no second read-back (and no second wait) is added to the call.
        GSharpKernelProvider.Instance.KernelBasicMath.GetBitLengths(
            workspace, mod, exp, out var bActualBits, out var exponentBits);
        if (bActualBits == 0)
        {
            throw new DivideByZeroException();
        }

        var plan = ModPowExponentPlan.FromBitLength(exponentBits);

        var lz = n * 32 - bActualBits;
        using var bNorm = new GpuBigUInt(workspace, n);
        // lz is the count of leading zero bits of the modulus in its n words: only zero bits are shifted out
        GpuBigIntMath.ShiftLeftUnchecked(mod, lz, bNorm);

        // Maximum size of operand A during ModPow is (2 * n) words (product of two n-word numbers).
        var marginBits = 512;
        var marginWords = marginBits / 32;
        var targetBits = CooperativeMegaKernelLauncher.ModPowMegaTargetBits(n);
        var targetWords = (targetBits + 31) / 32;

        using var reciprocalNorm = new GpuBigUInt(workspace, targetWords);
        GpuBigIntDivRem.Reciprocal(bNorm, reciprocalNorm, targetBits, marginWords);

        // Truncated on purpose: the reciprocal of a modulus of 1 is 2^targetBits, one bit wider than the buffer the
        // kernel reads; any power modulo 1 is 0, whatever the reciprocal. Every other modulus fits.
        using var reciprocalOfB = new GpuBigUInt(workspace, targetWords);
        GpuBigIntMath.ShiftAndResize(reciprocalNorm, lz, reciprocalOfB);

        // 2. Square and Multiply MegaKernel (Zero-Sync GPU Offloading) - Chunked for TDR avoidance
        // ModPow runs one block, so smCount is 1, and it keeps two residue columns of 16-bit digits. ChooseBlockDim
        // sees the points of one column: it selects 256 threads up to 512 points, 512 up to 1024, and the largest
        // fitting block above.
        var shape = CooperativeMegaKernelLauncher.PrepareLaunchShape(
            workspace,
            NttWorkspaceBuffers.MegaKernelResidueCount16,
            CooperativeMegaKernelLauncher.ModPowMegaProductWords(n),
            static () => GpuBigIntDivRemKernels.ResolveModPowNttMegaKernel(),
            CooperativeMegaKernelLauncher.ModPowKernelName,
            smCount: 1);

        GSharpKernelProvider.Instance.KernelAdvancedMath.ExecuteModPowNttMegaKernelPlanned(
            workspace,
            baseVal, resultBuffer, mod, reciprocalOfB, exp, in plan,
            n, targetBits,
            gridDim: 1, blockDim: shape.BlockDim, afterLaunches);
    }
}
