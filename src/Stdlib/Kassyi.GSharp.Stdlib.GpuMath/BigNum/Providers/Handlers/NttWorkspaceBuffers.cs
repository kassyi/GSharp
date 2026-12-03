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

    /// <summary>
    /// The number of NTT primes whose twiddle tables a transform length keeps (see <see cref="Twiddle"/>).
    /// </summary>
    public const int TwiddlePrimeCount = 3;

    public readonly int ResidueCount;
    public readonly int TransformLength;
    public readonly uint InverseLength1;
    public readonly uint InverseLength2;
    public readonly uint InverseLength3;
    public readonly KernelAdvancedMathHandler.TwiddleCache Twiddle;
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
        Twiddle = handler.GetOrCreateTwiddleFactors(workspace, m);

        ProductBuf = workspace.RentTemp(slotWords);
        Kept1Buf = workspace.RentTemp(slotWords);
        Kept2Buf = workspace.RentTemp(slotWords);
        Kept3Buf = rentsModulusSlot ? workspace.RentTemp(slotWords) : null;
        TmpBuf = workspace.RentTemp(slotWords);

        UncarriedLow = workspace.RentTemp(m);
        UncarriedMid = residueCount == MegaKernelResidueCount32 ? workspace.RentTemp(m) : null;
        UncarriedHigh = workspace.RentTemp(m);

        ChunkSize = carryChunkSize;
        NumBlocks = (maxOutWords + ChunkSize - 1) / ChunkSize;
        BlockCarries = workspace.RentTemp(NumBlocks * 2);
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
        ProductBuf.Dispose();
        Kept1Buf.Dispose();
        Kept2Buf.Dispose();
        Kept3Buf?.Dispose();

        TmpBuf.Dispose();
        UncarriedLow.Dispose();
        UncarriedMid?.Dispose();
        UncarriedHigh.Dispose();
        BlockCarries.Dispose();
    }
}
