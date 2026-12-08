using Xunit.Abstractions;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

// Property checked here (property-test-design §1): a row kernel of the standalone products keeps to its register
// budget, so a kernel that grows past it loses a block per multiprocessor wherever that costs one. For the launch sizes
// of Ntt35ConvolutionLauncher (min(512, max(256, L / 2)) threads and (L + L / 32 + L) * 4 bytes of dynamic shared
// memory for a row of L points) the oracle is min(the ceiling that the device allows without registers, the blocks
// that RegisterBudget registers per thread fit). The ceiling is min(resident threads / block size, shared memory /
// (block shared memory + the reserved bytes), blocks per multiprocessor), taken from the device attributes. A kernel
// that takes more registers per thread fits fewer blocks than that, and the launch then runs the extra blocks of its
// grid after the first ones instead of beside them, without an error. Nothing in the test is tied to one GPU: on a
// device with 2048 resident threads (sm_80, sm_90) registers already limit a 40-register kernel below the
// register-free ceiling, and the oracle accounts for that; a device with less shared memory has a lower ceiling and
// the same property.
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class Ntt35RowKernelOccupancyTests(ITestOutputHelper output)
{
    // The register budget of the three-row kernels (row, fused middle square, fused middle multiply).
    private const int RegisterBudget = 40;

    // Registers are allocated per warp in units of 256 from sm_50 on.
    private const int WarpRegisterAllocationUnit = 256;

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

    // The check can fail: a kernel of 48 registers per thread fits 5 blocks of 256 threads and 2 blocks of 512 threads
    // per multiprocessor on a 65536-register device, against 6 and 3 at the budget, so it is red at 512 and 2048 points
    // on every device and at 4096 points on sm_80 and sm_90 (on sm_86 shared memory limits 4096 points to 2 blocks).
    // Mutant run (before the fused product kernel existed: selection helpers in the residue kernels raised the fused
    // middle square kernel from 40 to 48 registers; sm_86): red at 512 and 2048 points for FusedMiddleSquare, green
    // for the other four inputs of that run.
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
        var registerBlocks = BlocksPerMultiprocessorByRegisters(blockSize);
        var expected = Math.Min(ceiling, registerBlocks);
        CudaException.ThrowIfError(
            CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(
                out var active, hfunc, blockSize, sharedMemBytes));
        output.WriteLine(
            $"{kernel} L={rowLength}: {attributes.NumRegs} registers/thread, {attributes.LocalSizeBytes} B local, " +
            $"{blockSize} threads, {sharedMemBytes} B dynamic shared: {active} blocks/SM, ceiling {ceiling}, " +
            $"registerBlocks({RegisterBudget}) {registerBlocks}");
        Assert.True(
            active >= expected,
            $"{kernel} L={rowLength}: {active} blocks/SM < min(ceiling {ceiling}, registerBlocks {registerBlocks})");
    }

    private static int BlocksPerMultiprocessorWithoutRegisters(int blockSize, int sharedMemBytes)
    {
        var maxThreads = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxThreadsPerMultiprocessor);
        var sharedPerSm = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxSharedMemoryPerMultiprocessor);
        var reservedPerBlock = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.ReservedSharedMemoryPerBlock);
        var maxBlocks = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxBlocksPerMultiprocessor);
        return Math.Min(maxThreads / blockSize, Math.Min(sharedPerSm / (sharedMemBytes + reservedPerBlock), maxBlocks));
    }

    private static int BlocksPerMultiprocessorByRegisters(int blockSize)
    {
        var registersPerSm = DeviceAttribute(CudaDriverApi.CuDeviceAttribute.MaxRegistersPerMultiprocessor);
        var unit = WarpRegisterAllocationUnit;
        var registersPerWarp = (RegisterBudget * 32 + unit - 1) / unit * unit;
        return registersPerSm / (registersPerWarp * (blockSize / 32));
    }

    private static int DeviceAttribute(CudaDriverApi.CuDeviceAttribute attribute)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuCtxGetDevice(out var device));
        CudaException.ThrowIfError(CudaDriverApi.cuDeviceGetAttribute(out var value, attribute, device));
        return value;
    }
}
