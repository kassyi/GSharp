#nullable enable
using System.Linq;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// The managed path registers the memory of the arguments with the race detector when a grid starts, and the kernel
/// still computes what it did without the registration: the pinned ranges are the arguments' own memory.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.DeviceExclusive)]
public class ManagedRaceRangeTests
{
    private const int Threads = 32;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void SumArgumentsKernel_ArgumentsOfEveryKind_ComputesTheSumAndRegistersEachRange()
    {
        var a = Enumerable.Range(0, Threads).ToArray();
        var s = Enumerable.Repeat(100, Threads).ToArray();
        var total = 1000;
        var h = new RaceRangeHolder { Data = Enumerable.Repeat(10000, Threads).ToArray(), Offset = 7 };
        var output = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchSumArgumentsKernel(a, s, ref total, h, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        for (var t = 0; t < Threads; t++)
        {
            Assert.Equal(t + 100 + 1000 + 10000 + 7, output[t]);
        }

        var launch = Assert.Single(capture.Launches);
        Assert.Equal(["a", "s", "total", "h.Data", "output"], launch.Select(static r => r.Name).ToArray());
        Assert.Equal([Threads * 4, Threads * 4, 4, Threads * 4, Threads * 4], launch.Select(static r => (int)r.Length).ToArray());
        Assert.All(launch, static r =>
        {
            Assert.Equal(4, r.ElementSize);
            Assert.NotEqual(0, r.Start);
        });
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ScalarKernel_OnlyAScalarAndTheOutput_RegistersTheOutputOnly()
    {
        var output = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() => ManagedRaceRangeKernels.LaunchScalarKernel(5, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        for (var t = 0; t < Threads; t++)
        {
            Assert.Equal(5 + t + 1, output[t]);
        }

        var launch = Assert.Single(capture.Launches);
        Assert.Equal("output", Assert.Single(launch).Name);
    }

    // The detector starts a new epoch of a block when the block starts and each time a barrier releases its threads
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1u)]
    [InlineData(3u)]
    public void ScalarKernel_BlocksWithOneBarrier_StartAnEpochPerBlockAndPerRelease(uint blocks)
    {
        var output = new int[Threads * (int)blocks];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchScalarKernel(5, output, gridDimX: blocks, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        // The state machine goes through every block once more in a round where no thread is left to run, so it starts
        // more epochs than there are blocks; the stack form starts one
        Assert.InRange(capture.BlockStarts, (int)blocks, 2 * (int)blocks);
        Assert.Equal((int)blocks, capture.BarrierReleases);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RaceAssign_ValueFromAnotherCall_StoresTheValueReportsTheWriteAndReturnsIt()
    {
        var cells = new int[2];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            var result = ManagedGpuContext.__gsharp_race_assign(ref cells[1], 42, 0);

            Assert.Equal(42, result);
        }
        finally
        {
            capture.Dispose();
        }

        Assert.Equal([0, 42], cells);
        var report = Assert.Single(capture.Reports);
        Assert.Equal(ManagedRaceAccessKind.Write, report.Kind);
        Assert.Equal(sizeof(int), report.Size);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CooperativeKernel_BlocksInPhases_RegistersTheArrays()
    {
        var input = Enumerable.Range(0, Threads).ToArray();
        var output = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchCooperativeKernel(input, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        for (var t = 0; t < Threads; t++)
        {
            Assert.Equal(t + 2, output[t]);
        }

        var launch = Assert.Single(capture.Launches);
        Assert.Equal(["input", "output"], launch.Select(static r => r.Name).ToArray());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void SumArgumentsKernel_TwoLaunches_RegisterEachGridSeparately()
    {
        var output = new int[Threads];
        var s = new int[Threads];
        var total = 0;
        var h = new RaceRangeHolder { Data = new int[Threads] };
        var a = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchSumArgumentsKernel(a, s, ref total, h, output, blockDimX: Threads));
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchSumArgumentsKernel(a, s, ref total, h, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        Assert.Equal(2, capture.Launches.Length);
    }
}
