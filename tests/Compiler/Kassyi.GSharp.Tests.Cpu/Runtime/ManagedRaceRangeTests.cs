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
    public void ReturningKernel_ArrayAndSpan_ReturnsTheSumAndRegistersBothRanges()
    {
        var a = Enumerable.Range(0, Threads).ToArray();
        var s = Enumerable.Repeat(100, Threads).ToArray();
        int[] results = [];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                results = ManagedRaceRangeKernels.LaunchReturningKernel(a, s, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        for (var t = 0; t < Threads; t++)
        {
            Assert.Equal(t + 100, results[t]);
        }

        var launch = Assert.Single(capture.Launches);
        Assert.Equal(["a", "s"], launch.Select(static r => r.Name).ToArray());
        Assert.Equal([Threads * 4, Threads * 4], launch.Select(static r => (int)r.Length).ToArray());
    }

    // The state machine registers the array of a ref parameter; the stack form does the same
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RefArrayKernel_RefParameter_RegistersTheArrayItHolds()
    {
        var a = Enumerable.Range(0, Threads).ToArray();
        var output = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() => ManagedRaceRangeKernels.LaunchRefArrayKernel(ref a, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        for (var t = 0; t < Threads; t++)
        {
            Assert.Equal(t + 1, output[t]);
        }

        var launch = Assert.Single(capture.Launches);
        Assert.Equal(["a", "output"], launch.Select(static r => r.Name).ToArray());
        Assert.Equal([Threads * 4, Threads * 4], launch.Select(static r => (int)r.Length).ToArray());
    }

    // The ranges are made at launch, before the kernel runs: a null array must not throw there (it has no range)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void NullArrayUnusedKernel_ManagedPath_RunsAndRegistersAnEmptyRange()
    {
        var output = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchNullArrayUnusedKernel(null!, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        Assert.Equal(Enumerable.Range(1, Threads).ToArray(), output);
        // The null array is handed over as an empty range, which the detector drops
        var launch = Assert.Single(capture.Launches);
        Assert.Equal(["a", "output"], launch.Select(static r => r.Name).ToArray());
        Assert.Equal(0, (int)launch[0].Length);
        Assert.Equal(Threads * 4, (int)launch[1].Length);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void NullArrayUnusedKernel_DefaultPath_Runs()
    {
        var output = new int[Threads];

        ManagedRaceRangeKernels.LaunchNullArrayUnusedKernel(null!, output, blockDimX: Threads);

        Assert.Equal(Enumerable.Range(1, Threads).ToArray(), output);
    }

    // A kernel that reads the null array keeps the error it has without the registration
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void NullArrayReadKernel_ManagedPath_ThrowsWhereTheKernelReadsIt()
    {
        var output = new int[Threads];

        var failure = Record.Exception(() => ManagedKernelRun.Run(() =>
            ManagedRaceRangeKernels.LaunchNullArrayReadKernel(null!, output, blockDimX: Threads)));

        Assert.NotNull(failure);
        Assert.IsType<NullReferenceException>(failure);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void NullArrayReadKernel_DefaultPath_Throws()
    {
        var output = new int[Threads];

        var failure = Record.Exception(() =>
            ManagedRaceRangeKernels.LaunchNullArrayReadKernel(null!, output, blockDimX: Threads));

        Assert.NotNull(failure);
    }

    // The write is reported when it happens, in the epoch after the barrier that its value waited at: the first target
    // after one release, the chained pair after two, the field of the array element after three
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void WaitingValueKernel_ValueThatWaitsAtABarrier_ReportsEachWriteAfterTheBarrier()
    {
        var s = new int[Threads];
        var chained = new int[Threads];
        var cells = new RaceCell[Threads];
        var a = Enumerable.Range(0, Threads).ToArray();

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchWaitingValueKernel(s, chained, cells, a, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        for (var t = 0; t < Threads; t++)
        {
            Assert.Equal(t + 1, s[t]);
            Assert.Equal(t + 1, chained[t]);
            Assert.Equal(t + 1, cells[t].Value);
        }

        var reports = capture.Reports;
        var releases = capture.ReportReleases;
        Assert.NotEmpty(reports);
        var writeReleases = reports.Zip(releases, static (report, release) => (report, release))
            .Where(static pair => pair.report.Kind == ManagedRaceAccessKind.Write)
            .Select(static pair => pair.release)
            .OrderBy(static release => release)
            .ToArray();
        Assert.Equal(
            Enumerable.Repeat(1, Threads).Concat(Enumerable.Repeat(2, 2 * Threads)).Concat(Enumerable.Repeat(3, Threads))
                .ToArray(),
            writeReleases);
    }

    // The unsigned minimum and maximum have their own families, the signed ones keep theirs
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MinMaxKernel_UnsignedAndSignedExtremes_ReportTheirOwnFamilies()
    {
        var u = new uint[2];
        var i = new int[2];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() => ManagedRaceRangeKernels.LaunchMinMaxKernel(u, i, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        Assert.Equal(0u, u[0]);
        Assert.Equal((uint)(Threads - 1), u[1]);
        Assert.Equal(0, i[0]);
        var families = capture.Reports.Select(static report => report.Family).Distinct().OrderBy(static f => f).ToArray();
        Assert.Equal(
            new[] { ManagedRaceAtomicFamily.Min, ManagedRaceAtomicFamily.MinUnsigned, ManagedRaceAtomicFamily.MaxUnsigned }
                .OrderBy(static f => f).ToArray(),
            families);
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

    // The detector starts a new epoch of a block when the block starts and each time a barrier releases its threads. The
    // stack form starts the block once (a kernel with no barrier has no stack form and runs on the state machine). The
    // state machine runs its grid loop once more after the last thread has ended, which starts every block once again:
    // two starts per block, whatever the number of barriers
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 1u)]
    [InlineData(0, 3u)]
    [InlineData(1, 1u)]
    [InlineData(1, 3u)]
    [InlineData(2, 1u)]
    [InlineData(2, 3u)]
    public void Kernel_BlocksWithBarriers_StartAnEpochPerBlockAndPerRelease(int barriers, uint blocks)
    {
        var output = new int[Threads * (int)blocks];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
            {
                switch (barriers)
                {
                    case 0:
                        ManagedRaceRangeKernels.LaunchNoBarrierKernel(5, output, gridDimX: blocks, blockDimX: Threads);
                        break;
                    case 1:
                        ManagedRaceRangeKernels.LaunchScalarKernel(5, output, gridDimX: blocks, blockDimX: Threads);
                        break;
                    default:
                        ManagedRaceRangeKernels.LaunchTwoBarrierKernel(5, output, gridDimX: blocks, blockDimX: Threads);
                        break;
                }
            });
        }
        finally
        {
            capture.Dispose();
        }

        // A kernel with no barrier has no stack form, so the stack build runs it on the state machine as well
#if GSHARP_MANAGED_STACK
        var startsPerBlock = barriers == 0 ? 2 : 1;
#else
        const int startsPerBlock = 2;
#endif
        Assert.Equal(startsPerBlock * (int)blocks, capture.BlockStarts);
        Assert.Equal(barriers * (int)blocks, capture.BarrierReleases);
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

    // A location of a ref struct type (a ref local or a ref parameter that holds a span) is assigned like any other
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void RaceAssign_LocationOfARefStructType_StoresTheValueAndReturnsIt()
    {
        var first = new int[2];
        var second = new int[3];
        var location = new Span<int>(first);

        var result = ManagedGpuContext.__gsharp_race_assign(ref location, new Span<int>(second), 0);

        Assert.Equal(3, result.Length);
        Assert.Equal(3, location.Length);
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
        var a2 = new int[Threads * 2];
        var s2 = new int[Threads * 2];
        var h2 = new RaceRangeHolder { Data = new int[Threads * 2] };
        var output2 = new int[Threads * 2];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchSumArgumentsKernel(a, s, ref total, h, output, blockDimX: Threads));
            // The second launch gets arrays of twice the length
            ManagedKernelRun.Run(() =>
                ManagedRaceRangeKernels.LaunchSumArgumentsKernel(a2, s2, ref total, h2, output2, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        // Each launch registers its own five ranges, for the arrays it was given
        Assert.Equal(2, capture.Launches.Length);
        Assert.All(capture.Launches, static launch =>
            Assert.Equal(["a", "s", "total", "h.Data", "output"], launch.Select(static r => r.Name).ToArray()));
        Assert.Equal([Threads * 4, Threads * 4, 4, Threads * 4, Threads * 4],
            capture.Launches[0].Select(static r => (int)r.Length).ToArray());
        Assert.Equal([Threads * 8, Threads * 8, 4, Threads * 8, Threads * 8],
            capture.Launches[1].Select(static r => (int)r.Length).ToArray());
        Assert.NotEqual(capture.Launches[0][0].Start, capture.Launches[1][0].Start);
    }

    // A site table that was compiled against the five-argument form binds to the constructor by its signature: the CLR
    // lookup is the check (a source-level call would bind to the one with the optional parameter as well)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedRaceSite_FiveArgumentConstructor_StaysAndMeansAnAccessThatIsChecked()
    {
#pragma warning disable RS0030 // Category 7: the CLR is the oracle for which constructor a compiled site table binds to
        var constructor = typeof(ManagedRaceSite).GetConstructor(
            [typeof(string), typeof(int), typeof(int), typeof(string), typeof(ManagedRaceAccessKind)]);
        Assert.NotNull(constructor);
        var site = Assert.IsType<ManagedRaceSite>(constructor.Invoke(["K.cu.cs", 3, 4, "Kernel", ManagedRaceAccessKind.Read]));
#pragma warning restore RS0030

        Assert.Equal(ManagedRaceSiteCheck.Checked, site.Check);
        Assert.Equal(("K.cu.cs", 3, 4, "Kernel"), (site.File, site.Line, site.Column, site.Member));
    }

    // A grid that the launch rejects is not one that the capture counts
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void InitializeGrid_RejectedBlockCountBeforeAValidLaunch_CapturesOneLaunch()
    {
        var a = Enumerable.Range(0, Threads).ToArray();
        var output = new int[Threads];

        var capture = ManagedRaceCapture.Begin();
        try
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => ManagedGpuContext.InitializeGrid(-1, 0u, false, default));
            ManagedKernelRun.Run(() => ManagedRaceRangeKernels.LaunchRefArrayKernel(ref a, output, blockDimX: Threads));
        }
        finally
        {
            capture.Dispose();
        }

        Assert.Single(capture.Launches);
    }
}
