using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Rents and owns the eight per-iteration device scratch buffers for
/// <see cref="KernelAdvancedMathHandler.ExecuteModPowNttMegaKernel"/>.
/// </summary>
internal readonly struct ModPowIterationBuffers : IDisposable
{
    public required GpuBigUInt CurrentProduct { get; init; }

    public required GpuBigUInt Diff { get; init; }

    public required GpuBigUInt NextIter { get; init; }

    public required GpuBigUInt NextXUnshifted { get; init; }

    public required GpuBigUInt NextXShifted { get; init; }

    public required GpuBigUInt AxSquared { get; init; }

    public required GpuBigUInt XSquared { get; init; }

    public required GpuBigUInt ModulusExpanded { get; init; }

    public static ModPowIterationBuffers Rent(GpuWorkspace workspace, int outWords, int n)
    {
        GpuBigUInt currentProduct = default;
        GpuBigUInt diff = default;
        GpuBigUInt nextIter = default;
        GpuBigUInt nextXUnshifted = default;
        GpuBigUInt nextXShifted = default;
        GpuBigUInt axSquared = default;
        GpuBigUInt xSquared = default;
        GpuBigUInt modulusExpanded = default;
        try
        {
            currentProduct = workspace.RentTemp(outWords);
            diff = workspace.RentTemp(outWords);
            nextIter = workspace.RentTemp(outWords);
            nextXUnshifted = workspace.RentTemp(outWords);
            nextXShifted = workspace.RentTemp(outWords);
            axSquared = workspace.RentTemp(2 * n);
            xSquared = workspace.RentTemp(2 * n);
            modulusExpanded = workspace.RentTemp(outWords);
            return new ModPowIterationBuffers
            {
                CurrentProduct = currentProduct,
                Diff = diff,
                NextIter = nextIter,
                NextXUnshifted = nextXUnshifted,
                NextXShifted = nextXShifted,
                AxSquared = axSquared,
                XSquared = xSquared,
                ModulusExpanded = modulusExpanded
            };
        }
        catch
        {
            modulusExpanded.Dispose();
            xSquared.Dispose();
            axSquared.Dispose();
            nextXShifted.Dispose();
            nextXUnshifted.Dispose();
            nextIter.Dispose();
            diff.Dispose();
            currentProduct.Dispose();
            throw;
        }
    }

    public GpuBigIntDivRemKernels.AotContexts.IterationScratch ToIterationScratch() => new()
    {
        CurrentProduct = CurrentProduct.ToProxy(),
        Diff = Diff.ToProxy(),
        NextIter = NextIter.ToProxy(),
        NextXUnshifted = NextXUnshifted.ToProxy(),
        NextXShifted = NextXShifted.ToProxy(),
        AxSquared = AxSquared.ToProxy(),
        XSquared = XSquared.ToProxy(),
        ModulusExpanded = ModulusExpanded.ToProxy()
    };

    public void Dispose()
    {
        ModulusExpanded.Dispose();
        XSquared.Dispose();
        AxSquared.Dispose();
        NextXShifted.Dispose();
        NextXUnshifted.Dispose();
        NextIter.Dispose();
        Diff.Dispose();
        CurrentProduct.Dispose();
    }
}
