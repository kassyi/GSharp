using Kassyi.GSharp.Runtime.Interop;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// A call on a struct at an unaligned offset whose callee may reach the same memory through an argument is not copied
/// (a copy would hide the callee's own change from what it reads through the argument, which C# shows): it is passed
/// as before and still faults on CUDA. A GPU fault, run in a child process of its own and only in
/// <c>just test-gpu-trap</c>.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class UnalignedReceiverTrapTests
{
    private const int MisalignedAddress = 716;

    [SkippableFact]
    [Category(TestCategory.GpuTrap)]
    [Scenario(TestScenario.SadPath)]
    public void MayAliasArgument_OnCuda_StillFaultsWithMisalignedAddress()
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        if (!IsolatedTestProcess.IsChild(nameof(MayAliasArgument_OnCuda_StillFaultsWithMisalignedAddress)))
        {
            CudaTrapRuns.RunIsolated(typeof(UnalignedReceiverTrapTests),
                nameof(MayAliasArgument_OnCuda_StillFaultsWithMisalignedAddress));
            return;
        }

        var d = UnalignedReceiverScenarios.NewOuters();
        var r = new int[1];
        var ex = Assert.Throws<CudaException>(() =>
            UnalignedReceiverKernels.LaunchMayAliasArgumentKernel(d, r, blockDimX: 1));
        Assert.Equal(MisalignedAddress, (int)ex.Result);
    }
}
