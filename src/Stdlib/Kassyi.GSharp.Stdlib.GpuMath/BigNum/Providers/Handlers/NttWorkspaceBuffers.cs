using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Rents and exposes the shared NTT residue and carry-resolution scratch buffers for cooperative mega-kernel launches.
/// </summary>
/// <remarks>
/// Every residue slot holds <see cref="ResidueCount"/> columns of <see cref="TransformLength"/> words back to back, and
/// so does <see cref="TmpBuf"/>, which the transposes of a transform use as the second copy of the slot. A product of
/// 16-bit digits (modular exponentiation) uses <see cref="MegaKernelResidueCount16"/> columns and two uncarried
/// accumulators; a product of 32-bit digits (inverse square root and reciprocal) uses
/// <see cref="MegaKernelResidueCount32"/> columns and three.
/// </remarks>
internal readonly struct NttWorkspaceBuffers : IDisposable
{
    /// <summary>
    /// The number of residue columns (primes) of the products of 16-bit digits: the first two NTT primes. The
    /// modular exponentiation mega-kernel runs in one block, which cannot spread three columns over blocks, and a
    /// one-row transform of three columns takes more butterfly stages than one of two.
    /// </summary>
    public const int MegaKernelResidueCount16 = 2;

    /// <summary>
    /// The number of residue columns (primes) of the products of 32-bit digits: all three NTT primes, which hold
    /// coefficients of products of up to <see cref="CooperativeMegaKernelLauncher.MaxProductWords"/> words exactly.
    /// </summary>
    public const int MegaKernelResidueCount32 = 3;

    public readonly int ResidueCount;
    public readonly int TransformLength;
    public readonly uint InverseLength1;
    public readonly uint InverseLength2;
    public readonly uint InverseLength3;
    public readonly NttTwiddleCache.Entry Twiddle;
    public readonly GpuBigUInt ProductBuf;
    public readonly GpuBigUInt Kept1Buf;
    public readonly GpuBigUInt Kept2Buf;
    public readonly GpuBigUInt? Kept3Buf;
    public readonly GpuBigUInt TmpBuf;
    public readonly GpuBigUInt UncarriedLow;
    public readonly GpuBigUInt? UncarriedMid;
    public readonly GpuBigUInt UncarriedHigh;
    public readonly GpuBigUInt BlockCarries;
    public readonly int NumBlocks;
    public readonly int ChunkSize;

    public NttWorkspaceBuffers(GpuWorkspace workspace, int residueCount, int requiredLen, int maxOutWords,
        int carryChunkSize, KernelAdvancedMathHandler handler, bool rentsModulusSlot = false)
    {
        var m = CooperativeMegaKernelLauncher.TransformLengthFor(residueCount, requiredLen);
        var slotWords = residueCount * m;
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;

        ResidueCount = residueCount;
        TransformLength = m;
        InverseLength1 = primes[0].InverseOfLength(m);
        InverseLength2 = primes[1].InverseOfLength(m);
        InverseLength3 = residueCount == MegaKernelResidueCount32 ? primes[2].InverseOfLength(m) : 0u;
        Twiddle = handler.Twiddles.GetOrCreate(workspace, m, residueCount);

        ChunkSize = carryChunkSize;
        NumBlocks = (maxOutWords + ChunkSize - 1) / ChunkSize;

        // A rent that fails must not leave the earlier ones leased until the workspace is disposed: the caller has no
        // instance to dispose, so the constructor releases what it rented.
        GpuBigUInt? product = null;
        GpuBigUInt? kept1 = null;
        GpuBigUInt? kept2 = null;
        GpuBigUInt? kept3 = null;
        GpuBigUInt? tmp = null;
        GpuBigUInt? uncarriedLow = null;
        GpuBigUInt? uncarriedMid = null;
        GpuBigUInt? uncarriedHigh = null;
        GpuBigUInt? blockCarries = null;
        try
        {
            product = workspace.RentTemp(slotWords);
            kept1 = workspace.RentTemp(slotWords);
            kept2 = workspace.RentTemp(slotWords);
            kept3 = rentsModulusSlot ? workspace.RentTemp(slotWords) : null;
            tmp = workspace.RentTemp(slotWords);

            uncarriedLow = workspace.RentTemp(m);
            uncarriedMid = residueCount == MegaKernelResidueCount32 ? workspace.RentTemp(m) : null;
            uncarriedHigh = workspace.RentTemp(m);
            blockCarries = workspace.RentTemp(NumBlocks * 2);
        }
        catch (Exception ex)
        {
            List<Exception>? releaseErrors = null;
            GpuBigUIntRelease.ReleaseIfAllocated(blockCarries, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(uncarriedHigh, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(uncarriedMid, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(uncarriedLow, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(tmp, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(kept3, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(kept2, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(kept1, ref releaseErrors);
            GpuBigUIntRelease.ReleaseIfAllocated(product, ref releaseErrors);
            GpuBigUIntRelease.ThrowIfReleaseFailed(ex, releaseErrors);
            throw;
        }

        ProductBuf = product.Value;
        Kept1Buf = kept1.Value;
        Kept2Buf = kept2.Value;
        Kept3Buf = kept3;
        TmpBuf = tmp.Value;
        UncarriedLow = uncarriedLow.Value;
        UncarriedMid = uncarriedMid;
        UncarriedHigh = uncarriedHigh.Value;
        BlockCarries = blockCarries.Value;
    }

    /// <summary>
    /// Throws when a mega-kernel context does not ask for exactly the <paramref name="expectedResidueCount"/> residue
    /// columns of its kernel (<see cref="MegaKernelResidueCount16"/> for modular exponentiation,
    /// <see cref="MegaKernelResidueCount32"/> for the inverse square root and the reciprocal). The kernels read the
    /// count from the context and the primes from the first columns, so a context built without it (0) would unpack
    /// nothing and transform with a zero modulus, and a context with another count would read buffers of another
    /// layout; the check costs nothing on the device.
    /// </summary>
    internal static void ThrowIfUnsupportedResidueCount(int residueCount, int expectedResidueCount)
    {
        if (residueCount != expectedResidueCount)
        {
            throw new InvalidOperationException(
                $"A mega-kernel NTT context of this kernel needs Ntt.ResidueCount = {expectedResidueCount} " +
                $"({expectedResidueCount} residue columns, the first {expectedResidueCount} NTT primes), but the " +
                $"context has {residueCount}.");
        }
    }

    public GpuBigIntSqrtKernels.AotContexts.NttConvolutionScratch ToSqrtScratch() => new()
    {
        Product = new GpuBigIntSqrtKernels.AotContexts.NttResidues { Words = ProductBuf.ToProxy() },
        Kept1 = new GpuBigIntSqrtKernels.AotContexts.NttResidues { Words = Kept1Buf.ToProxy() },
        Kept2 = new GpuBigIntSqrtKernels.AotContexts.NttResidues { Words = Kept2Buf.ToProxy() },
        TmpBuf = TmpBuf.ToProxy(),
        UncarriedLow = UncarriedLow.ToProxy(),
        UncarriedMid = UncarriedMid is { } uncarriedMid ? uncarriedMid.ToProxy() : default,
        UncarriedHigh = UncarriedHigh.ToProxy(),
        BlockCarries = BlockCarries.ToProxy()
    };

    public GpuBigIntDivRemKernels.AotContexts.NttConvolutionScratch ToDivRemScratch() => new()
    {
        Product = new GpuBigIntDivRemKernels.AotContexts.NttResidues { Words = ProductBuf.ToProxy() },
        Kept1 = new GpuBigIntDivRemKernels.AotContexts.NttResidues { Words = Kept1Buf.ToProxy() },
        Kept2 = new GpuBigIntDivRemKernels.AotContexts.NttResidues { Words = Kept2Buf.ToProxy() },
        Kept3 = Kept3Buf is { } kept3Buf
            ? new GpuBigIntDivRemKernels.AotContexts.NttResidues { Words = kept3Buf.ToProxy() }
            : default,
        TmpBuf = TmpBuf.ToProxy(),
        UncarriedLow = UncarriedLow.ToProxy(),
        UncarriedMid = UncarriedMid is { } uncarriedMid ? uncarriedMid.ToProxy() : default,
        UncarriedHigh = UncarriedHigh.ToProxy(),
        BlockCarries = BlockCarries.ToProxy()
    };

    public void Dispose()
    {
        List<Exception>? errors = null;
        GpuBigUIntRelease.Release(ProductBuf, ref errors);
        GpuBigUIntRelease.Release(Kept1Buf, ref errors);
        GpuBigUIntRelease.Release(Kept2Buf, ref errors);
        GpuBigUIntRelease.ReleaseIfAllocated(Kept3Buf, ref errors);
        GpuBigUIntRelease.Release(TmpBuf, ref errors);
        GpuBigUIntRelease.Release(UncarriedLow, ref errors);
        GpuBigUIntRelease.ReleaseIfAllocated(UncarriedMid, ref errors);
        GpuBigUIntRelease.Release(UncarriedHigh, ref errors);
        GpuBigUIntRelease.Release(BlockCarries, ref errors);
        GpuBigUIntRelease.ThrowReleaseErrors(errors);
    }
}
