using Xunit.Abstractions;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

// Property checked here (property-test-design §1): registers are not what limits the blocks per multiprocessor of the
// row kernels of the standalone products. For the launch sizes of Ntt35ConvolutionLauncher (min(512, max(256, L / 2))
// threads and (L + L / 32 + L) * 4 bytes of dynamic shared memory for a row of L points) the oracle is the ceiling that
// the device allows without registers, min(resident threads / block size, shared memory / (block shared memory + the
// reserved bytes), blocks per multiprocessor), taken from the device attributes. A kernel that takes more registers per
// thread fits fewer blocks than that ceiling, and the launch then runs the extra blocks of its grid after the first
// ones instead of beside them, without an error. Nothing in the test is tied to one GPU: a device with less shared
// memory has a lower ceiling and the same property.
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class Ntt35RowKernelOccupancyTests(ITestOutputHelper output)
{
    // CU_DEVICE_ATTRIBUTE_MAX_BLOCKS_PER_MULTIPROCESSOR; CudaDriverApi does not name it.
    private const CudaDriverApi.CuDeviceAttribute MaxBlocksPerMultiprocessor = (CudaDriverApi.CuDeviceAttribute)106;

    /// <summary>The kernel and the row length of a launch: rows of 512, 2048 and 4096 points.</summary>
    public static TheoryData<string, int> RowLaunches() => new()
    {
        { "Row", 512 },
        { "Row", 2048 },
        { "Row", 4096 },
        { "FusedMiddleSquare", 512 },
        { "FusedMiddleSquare", 2048 },
        { "FusedMiddleSquare", 4096 },
        { "FusedMiddleMultiply", 512 },
        { "FusedMiddleMultiply", 2048 },
        { "FusedMiddleMultiply", 4096 },
    };

    // The check can fail: at 64 registers per thread a block of 512 threads takes half of the 65536 registers of a
    // multiprocessor, so a ceiling of 3 blocks falls to 2. The kernel of the launch that takes the three primes at once
    // is where such a rise would come from.
    // input: row length 512, 2048 and 4096 at the block size and shared memory of the launcher, for the row kernel and
    // the fused middle kernels
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(RowLaunches))]
    public void RowKernel_LauncherBlockSize_ReachesTheCeilingWithoutRegisters(string kernel, int rowLength)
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
        var blockSize = Math.Min(512, Math.Max(256, rowLength / 2));
        var sharedMemBytes = (uint)((rowLength + (rowLength >> 5) + rowLength) * 4);
        var ceiling = BlocksPerMultiprocessorWithoutRegisters(blockSize, (int)sharedMemBytes);
        CudaException.ThrowIfError(
            CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(
                out var active, hfunc, blockSize, sharedMemBytes));
        output.WriteLine(
            $"{kernel} L={rowLength}: {attributes.NumRegs} registers/thread, {attributes.LocalSizeBytes} B local, " +
            $"{blockSize} threads, {sharedMemBytes} B dynamic shared: {active} blocks/SM, ceiling {ceiling}");
        Assert.True(active >= ceiling, $"{kernel} L={rowLength}: {active} blocks/SM < ceiling {ceiling}");
    }

    private static int BlocksPerMultiprocessorWithoutRegisters(int blockSize, int sharedMemBytes)
    {
        var maxThreads = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxThreadsPerMultiprocessor);
        var sharedPerSm = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxSharedMemoryPerMultiprocessor);
        var reservedPerBlock = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.ReservedSharedMemoryPerBlock);
        var maxBlocks = DeviceAttribute(MaxBlocksPerMultiprocessor);
        return Math.Min(maxThreads / blockSize, Math.Min(sharedPerSm / (sharedMemBytes + reservedPerBlock), maxBlocks));
    }

    private static int DeviceAttribute(CudaDriverApi.CuDeviceAttribute attribute)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGetAttribute(out var value, attribute, device));
        return value;
    }
}
