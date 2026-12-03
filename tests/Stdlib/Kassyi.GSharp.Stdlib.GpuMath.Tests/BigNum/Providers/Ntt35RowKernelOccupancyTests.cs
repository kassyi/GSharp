using Xunit.Abstractions;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

// Property checked here (property-test-design §1): the row kernels of the standalone products fit at least as many
// blocks on a multiprocessor as they did before the three primes shared one launch (5 blocks of 256 threads with the
// 16.6 KB of a 2048-point row, 2 blocks of 512 threads with the 33.3 KB of a 4096-point row, the launch sizes of
// Ntt35ConvolutionLauncher), with the CUDA driver's occupancy query as the oracle. A kernel that takes more registers
// per thread fits fewer blocks, and the launch then runs the extra blocks of the grid after the first ones instead of
// beside them, without an error. The launcher sizes its grids for 6 and 3 persistent blocks per SM; the driver gives
// 5 and 2 on the device of the measurement, before and after the change alike.
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class Ntt35RowKernelOccupancyTests(ITestOutputHelper output)
{
    /// <summary>The kernel, the row length, the block size and the least blocks per SM of the launcher's launches.</summary>
    public static TheoryData<string, int, int, int> RowLaunches() => new()
    {
        { "Row", 2048, 256, 5 },
        { "Row", 4096, 512, 2 },
        { "FusedMiddleSquare", 2048, 256, 5 },
        { "FusedMiddleSquare", 4096, 512, 2 },
        { "FusedMiddleMultiply", 2048, 256, 5 },
        { "FusedMiddleMultiply", 4096, 512, 2 },
    };

    // The check can fail: a kernel above 48 registers per thread fits 4 blocks of 256 threads, not 5. The kernel of
    // the launch that takes the three primes at once is where such a rise would come from.
    // input: row length 2048 at 256 threads, 4096 at 512 threads, for the row kernel and the fused middle kernels
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(RowLaunches))]
    public void RowKernel_LauncherBlockSize_FitsTheBlocksPerSmOfTheGrid(
        string kernel, int rowLength, int blockSize, int blocksPerSm)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        using var scope = new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle);
        var hfunc = kernel switch
        {
            "Row" => Ntt35TablelessKernels.ResolveMultiplyNttTablelessSharedRowResiduesKernel(),
            "FusedMiddleSquare" => Ntt35TablelessKernels.ResolveMultiplyNttFusedMiddleSquareRowResiduesKernel(),
            _ => Ntt35TablelessKernels.ResolveMultiplyNttFusedMiddleMultiplyRowResiduesKernel()
        };
        var attributes = GpuKernelLoader.GetKernelAttributes(hfunc);
        var sharedMemBytes = (uint)((rowLength + (rowLength >> 5) + rowLength) * 4);
        CudaException.ThrowIfError(
            CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(
                out var active, hfunc, blockSize, sharedMemBytes));
        output.WriteLine(
            $"{kernel} L={rowLength}: {attributes.NumRegs} registers/thread, {attributes.LocalSizeBytes} B local, " +
            $"{blockSize} threads, {sharedMemBytes} B dynamic shared: {active} blocks/SM");
        Assert.True(active >= blocksPerSm, $"{kernel} L={rowLength}: {active} blocks/SM < {blocksPerSm}");
    }
}
