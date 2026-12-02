using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Rents and exposes the shared 2-prime NTT residue and carry-resolution scratch buffers for cooperative
/// mega-kernel launches.
/// </summary>
/// <remarks>
/// Every residue slot holds <see cref="ResidueCount"/> columns of <see cref="TransformLength"/> words back to back, and
/// so does <see cref="TmpBuf"/>, which the transposes of a transform use as the second copy of the slot.
/// </remarks>
internal readonly struct NttWorkspaceBuffers : IDisposable
{
    /// <summary>The number of residue columns (primes) the mega-kernel products transform in one pass.</summary>
    public const int ResidueCount = 2;

    public readonly int TransformLength;
    public readonly uint InverseLength1;
    public readonly uint InverseLength2;
    public readonly KernelAdvancedMathHandler.TwiddleCache Twiddle;
    public readonly GpuBigUInt ProductBuf;
    public readonly GpuBigUInt Kept1Buf;
    public readonly GpuBigUInt Kept2Buf;
    public readonly GpuBigUInt? Kept3Buf;
    public readonly GpuBigUInt TmpBuf;
    public readonly GpuBigUInt UncarriedLow;
    public readonly GpuBigUInt UncarriedHigh;
    public readonly GpuBigUInt BlockCarries;
    public readonly int NumBlocks;
    public readonly int ChunkSize;

    public NttWorkspaceBuffers(GpuWorkspace workspace, int requiredLen, int maxOutWords, int carryChunkSize,
        KernelAdvancedMathHandler handler, bool rentsModulusSlot = false)
    {
        var m = CooperativeMegaKernelLauncher.TransformLengthFor(requiredLen);
        var slotWords = ResidueCount * m;

        TransformLength = m;
        InverseLength1 = Ntt35ConvolutionLauncher.PrimeModulusSpec.All[0].InverseOfLength(m);
        InverseLength2 = Ntt35ConvolutionLauncher.PrimeModulusSpec.All[1].InverseOfLength(m);
        Twiddle = handler.GetOrCreateTwiddleFactors(workspace, m);

        ProductBuf = workspace.RentTemp(slotWords);
        Kept1Buf = workspace.RentTemp(slotWords);
        Kept2Buf = workspace.RentTemp(slotWords);
        Kept3Buf = rentsModulusSlot ? workspace.RentTemp(slotWords) : null;
        TmpBuf = workspace.RentTemp(slotWords);

        UncarriedLow = workspace.RentTemp(m);
        UncarriedHigh = workspace.RentTemp(m);

        ChunkSize = carryChunkSize;
        NumBlocks = (maxOutWords + ChunkSize - 1) / ChunkSize;
        BlockCarries = workspace.RentTemp(NumBlocks * 2);
    }

    /// <summary>
    /// Throws when a mega-kernel context does not ask for exactly <see cref="ResidueCount"/> residue columns. The
    /// kernels read the count from the context and use the first two primes, so a context built without it (0) would
    /// unpack nothing and transform with a zero modulus, and a context with another count would read buffers of
    /// another layout; the check costs nothing on the device.
    /// </summary>
    internal static void ThrowIfUnsupportedResidueCount(int residueCount)
    {
        if (residueCount != ResidueCount)
        {
            throw new InvalidOperationException(
                $"A mega-kernel NTT context needs Ntt.ResidueCount = {ResidueCount} (two residue columns, the first " +
                $"two NTT primes), but the context has {residueCount}.");
        }
    }

    public GpuBigIntSqrtKernels.AotContexts.NttConvolutionScratch ToSqrtScratch() => new()
    {
        Product = new GpuBigIntSqrtKernels.AotContexts.NttResidues { Words = ProductBuf.ToProxy() },
        Kept1 = new GpuBigIntSqrtKernels.AotContexts.NttResidues { Words = Kept1Buf.ToProxy() },
        Kept2 = new GpuBigIntSqrtKernels.AotContexts.NttResidues { Words = Kept2Buf.ToProxy() },
        TmpBuf = TmpBuf.ToProxy(),
        UncarriedLow = UncarriedLow.ToProxy(),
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
        UncarriedHigh.Dispose();
        BlockCarries.Dispose();
    }
}
