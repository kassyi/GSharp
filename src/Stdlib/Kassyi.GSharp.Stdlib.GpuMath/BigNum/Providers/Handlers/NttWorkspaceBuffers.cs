using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Rents and exposes the shared 2-prime NTT residue and carry-resolution scratch buffers for cooperative
/// mega-kernel launches.
/// </summary>
internal readonly struct NttWorkspaceBuffers : IDisposable
{
    public readonly int TransformLength;
    public readonly KernelAdvancedMathHandler.TwiddleCache Twiddle;
    public readonly GpuBigUInt ProductBuf1;
    public readonly GpuBigUInt ProductBuf2;
    public readonly GpuBigUInt Kept1Buf1;
    public readonly GpuBigUInt Kept1Buf2;
    public readonly GpuBigUInt Kept2Buf1;
    public readonly GpuBigUInt Kept2Buf2;
    public readonly GpuBigUInt? Kept3Buf1;
    public readonly GpuBigUInt? Kept3Buf2;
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

        TransformLength = m;
        Twiddle = handler.GetOrCreateTwiddleFactors(workspace, m);

        ProductBuf1 = workspace.RentTemp(m);
        ProductBuf2 = workspace.RentTemp(m);
        Kept1Buf1 = workspace.RentTemp(m);
        Kept1Buf2 = workspace.RentTemp(m);
        Kept2Buf1 = workspace.RentTemp(m);
        Kept2Buf2 = workspace.RentTemp(m);
        Kept3Buf1 = rentsModulusSlot ? workspace.RentTemp(m) : null;
        Kept3Buf2 = rentsModulusSlot ? workspace.RentTemp(m) : null;
        TmpBuf = workspace.RentTemp(m);

        UncarriedLow = workspace.RentTemp(m);
        UncarriedHigh = workspace.RentTemp(m);

        ChunkSize = carryChunkSize;
        NumBlocks = (maxOutWords + ChunkSize - 1) / ChunkSize;
        BlockCarries = workspace.RentTemp(NumBlocks * 2);
    }

    public GpuBigIntSqrtKernels.AotContexts.NttConvolutionScratch ToSqrtScratch() => new()
    {
        Product = new GpuBigIntSqrtKernels.AotContexts.NttResidues
        {
            Buffer1 = ProductBuf1.ToProxy(),
            Buffer2 = ProductBuf2.ToProxy()
        },
        Kept1 = new GpuBigIntSqrtKernels.AotContexts.NttResidues
        {
            Buffer1 = Kept1Buf1.ToProxy(),
            Buffer2 = Kept1Buf2.ToProxy()
        },
        Kept2 = new GpuBigIntSqrtKernels.AotContexts.NttResidues
        {
            Buffer1 = Kept2Buf1.ToProxy(),
            Buffer2 = Kept2Buf2.ToProxy()
        },
        TmpBuf = TmpBuf.ToProxy(),
        UncarriedLow = UncarriedLow.ToProxy(),
        UncarriedHigh = UncarriedHigh.ToProxy(),
        BlockCarries = BlockCarries.ToProxy()
    };

    public GpuBigIntDivRemKernels.AotContexts.NttConvolutionScratch ToDivRemScratch() => new()
    {
        Product = new GpuBigIntDivRemKernels.AotContexts.NttResidues
        {
            Buffer1 = ProductBuf1.ToProxy(),
            Buffer2 = ProductBuf2.ToProxy()
        },
        Kept1 = new GpuBigIntDivRemKernels.AotContexts.NttResidues
        {
            Buffer1 = Kept1Buf1.ToProxy(),
            Buffer2 = Kept1Buf2.ToProxy()
        },
        Kept2 = new GpuBigIntDivRemKernels.AotContexts.NttResidues
        {
            Buffer1 = Kept2Buf1.ToProxy(),
            Buffer2 = Kept2Buf2.ToProxy()
        },
        Kept3 = Kept3Buf1 is { } kept3Buf1 && Kept3Buf2 is { } kept3Buf2
            ? new GpuBigIntDivRemKernels.AotContexts.NttResidues
            {
                Buffer1 = kept3Buf1.ToProxy(),
                Buffer2 = kept3Buf2.ToProxy()
            }
            : default,
        TmpBuf = TmpBuf.ToProxy(),
        UncarriedLow = UncarriedLow.ToProxy(),
        UncarriedHigh = UncarriedHigh.ToProxy(),
        BlockCarries = BlockCarries.ToProxy()
    };

    public void Dispose()
    {
        ProductBuf1.Dispose();
        ProductBuf2.Dispose();
        Kept1Buf1.Dispose();
        Kept1Buf2.Dispose();
        Kept2Buf1.Dispose();
        Kept2Buf2.Dispose();
        Kept3Buf1?.Dispose();
        Kept3Buf2?.Dispose();

        TmpBuf.Dispose();
        UncarriedLow.Dispose();
        UncarriedHigh.Dispose();
        BlockCarries.Dispose();
    }
}
