using System.Runtime.CompilerServices;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Cuda;

/// <summary>
/// A thread that fails inside a <c>using</c> and waits in the <c>Dispose</c> at a barrier that counts a fixed number of
/// arrivals still reports its failure: the barrier takes a set abort word to mean that a failure is recorded, so the
/// word must not be set before the failing thread has recorded its own.
/// </summary>
/// <remarks>
/// [WHY] The timeout fails a test instead of waiting for a hang that the driver would end only by resetting the GPU.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class UsingUnwindBarrierTests
{
    // [WHY] A wait checks the abort word every 1024 polls, so only a slow arrival (spin) reaches the check; with spin 0
    // the wait completes before it
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(200000)]
    public async Task DisposeWaitsAtMBarrier_ThreadFailedInBody_ReportsTheFailure(int spin)
    {
        Skip.IfNot(GpuKernelLoader.IsDriverAvailable, "CUDA driver is not available.");
        int[] keys = [2, 0, 1, 0];
        var log = new int[2];
        var result = new int[64];

        var launch = Task.Run(() => Record.Exception(() =>
            UsingUnwindBarrierKernels.LaunchDisposeWaitsAtMBarrierKernel(keys, log, result, spin, blockDimX: 64)));
        var thrown = await launch.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.IsType<SwitchExpressionException>(thrown);
        Assert.Equal(1, log[0]);
    }
}
