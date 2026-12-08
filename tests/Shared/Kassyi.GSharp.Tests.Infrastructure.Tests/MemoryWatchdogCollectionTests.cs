#nullable enable
namespace Kassyi.GSharp.Tests.Infrastructure.Tests;

/// <summary>
/// Pins when the watchdog collects garbage before it counts, and that a breach still shows memory that tests keep
/// alive, with memory and a clock the test controls.
/// </summary>
public class MemoryWatchdogCollectionTests
{
    private const long Megabyte = 1024 * 1024;
    private const string Metric = "test peak";

    private long _peak;
    private long _current;
    private long _clock;
    private int _collections;
    private bool _throwOnNextRead;

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_ExactlyAtTheThreshold_DoesNotCollect()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);

        _current = 800 * Megabyte;
        bool atThreshold = watchdog.CollectGarbageIfNeeded();
        _current = 800 * Megabyte + 1;
        bool aboveThreshold = watchdog.CollectGarbageIfNeeded();

        Assert.False(atThreshold);
        Assert.True(aboveThreshold);
        Assert.Equal(1, _collections);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_WithoutABudget_DoesNotCollect()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 0);

        _current = 4096 * Megabyte;

        Assert.False(watchdog.CollectGarbageIfNeeded());
        Assert.Equal(0, _collections);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_WithinTenSeconds_CollectsOnlyOnce()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 900 * Megabyte;

        _clock = 5_000;
        Assert.True(watchdog.CollectGarbageIfNeeded());
        _current = 960 * Megabyte;
        _clock = 5_000 + MemoryWatchdog.CollectIntervalMilliseconds - 1;
        bool justBefore = watchdog.CollectGarbageIfNeeded();
        _clock = 5_000 + MemoryWatchdog.CollectIntervalMilliseconds;
        bool exactlyTenSeconds = watchdog.CollectGarbageIfNeeded();

        Assert.False(justBefore);
        Assert.True(exactlyTenSeconds);
        Assert.Equal(2, _collections);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_TheIntervalCountsFromTheEndOfTheCollection()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000, onCollect: () => _clock += 4_000);
        _current = 900 * Megabyte;
        _clock = 0;

        Assert.True(watchdog.CollectGarbageIfNeeded());
        _current = 960 * Megabyte;
        _clock = 4_000 + MemoryWatchdog.CollectIntervalMilliseconds - 1;

        Assert.False(watchdog.CollectGarbageIfNeeded());
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void ChurningTests_WithTheSamplerCollecting_StayUnderTheBudget()
    {
        Assert.False(RunChurn(collect: true));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void ChurningTests_WithoutACollection_BreakTheBudget()
    {
        // The control of the test above: the same memory model breaches when nothing collects
        Assert.True(RunChurn(collect: false));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_AfterACollection_WaitsForTheCommitToGrowAgain()
    {
        // A collection that frees nothing (the commit stays) must not repeat every interval
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 900 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        bool unchanged = watchdog.CollectGarbageIfNeeded();
        _current = 950 * Megabyte - 1;
        bool justBelowTheMargin = watchdog.CollectGarbageIfNeeded();
        _current = 950 * Megabyte;
        bool atTheMargin = watchdog.CollectGarbageIfNeeded();

        Assert.False(unchanged);
        Assert.False(justBelowTheMargin);
        Assert.True(atTheMargin);
        Assert.Equal(
            [new CollectionRecord(900 * Megabyte, 900 * Megabyte), new CollectionRecord(950 * Megabyte, 950 * Megabyte)],
            watchdog.Collections
        );
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_CommitLeftAbove95Percent_AsksForLessGrowthButStillForGrowth()
    {
        // 960 of 1000 leaves 40 MB below the budget: half of it, 20 MB, is the growth that allows the next collection
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 960 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        bool noGrowth = watchdog.CollectGarbageIfNeeded();
        _current = 980 * Megabyte - 1;
        bool justBelow = watchdog.CollectGarbageIfNeeded();
        _current = 980 * Megabyte;
        bool atTheLevel = watchdog.CollectGarbageIfNeeded();

        Assert.False(noGrowth);
        Assert.False(justBelow);
        Assert.True(atTheLevel);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_ACommitThatDoesNotGrow_IsNotCollectedEveryInterval()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 960 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        for (int interval = 0; interval < 5; interval++)
        {
            _clock += MemoryWatchdog.CollectIntervalMilliseconds;
            watchdog.CollectGarbageIfNeeded();
        }

        Assert.Equal(1, _collections);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_ALowSampleInsideTheInterval_LowersTheFloor()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 900 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        // The commit falls to 700 (below the threshold, inside the interval) and climbs back to 860
        _clock += 1_000;
        _current = 700 * Megabyte;
        bool low = watchdog.CollectGarbageIfNeeded();
        _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        _current = 860 * Megabyte;
        bool grown = watchdog.CollectGarbageIfNeeded();

        Assert.False(low);
        Assert.True(grown);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void EndOfRunFailure_WithAnotherTestStillRunning_ReportsIt()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Final");
        watchdog.TestStarting("A.Straggler");

        string? failure = watchdog.EndOfRunFailure("A.Final");

        Assert.NotNull(failure);
        Assert.Contains("ran while other tests were still running: A.Straggler.", failure, StringComparison.Ordinal);
        Assert.DoesNotContain("A.Final", failure, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void EndOfRunFailure_WithOnlyTheFinalTestRunning_Passes()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Final");

        Assert.Null(watchdog.EndOfRunFailure("A.Final"));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_MeasuresTheGrowthFromTheLowestCommitSinceTheCollection()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 900 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        // The commit falls to 810 (a decommit), then climbs 50 MB: that is growth, though 860 is below 900 + 50
        _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        _current = 810 * Megabyte;
        bool atTheLowest = watchdog.CollectGarbageIfNeeded();
        _current = 860 * Megabyte;
        bool grown = watchdog.CollectGarbageIfNeeded();

        Assert.False(atTheLowest);
        Assert.True(grown);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_AfterAFailedRead_StillWaitsForGrowth()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000, onCollect: () => _throwOnNextRead = true);
        _current = 960 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        for (int interval = 0; interval < 5; interval++)
        {
            _clock += MemoryWatchdog.CollectIntervalMilliseconds;
            watchdog.CollectGarbageIfNeeded();
        }

        Assert.Equal(1, _collections);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void CollectGarbageIfNeeded_CommitAlreadyOverTheBudget_AsksForTheFullMargin()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = 1010 * Megabyte;
        Assert.True(watchdog.CollectGarbageIfNeeded());

        _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        bool noGrowth = watchdog.CollectGarbageIfNeeded();
        _current = 1060 * Megabyte - 1;
        bool justBelow = watchdog.CollectGarbageIfNeeded();
        _current = 1060 * Megabyte;
        bool atTheMargin = watchdog.CollectGarbageIfNeeded();

        Assert.False(noGrowth);
        Assert.False(justBelow);
        Assert.True(atTheMargin);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void EndOfRunFailure_WithABreachAndAnotherTestRunning_ReportsBoth()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Final");
        watchdog.TestStarting("A.Straggler");
        _peak = 150 * Megabyte;

        string? failure = watchdog.EndOfRunFailure("A.Final");

        Assert.NotNull(failure);
        Assert.Contains("exceeded its memory budget", failure, StringComparison.Ordinal);
        Assert.Contains("ran while other tests were still running: A.Straggler.", failure, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void TestingAfterTheEndOfRunCheck_FailsTheTestInsteadOfGoingUnjudged()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Final");
        Assert.Null(watchdog.EndOfRunFailure("A.Final"));
        Assert.Null(watchdog.TestFinished("A.Final"));

        watchdog.TestStarting("A.Late");
        string? late = watchdog.TestFinished("A.Late");
        watchdog.TestStarting("A.Late");
        string? lateAgain = watchdog.TestFinished("A.Late");

        Assert.NotNull(late);
        Assert.Contains("The test A.Late started after the final memory check", late, StringComparison.Ordinal);
        Assert.NotNull(lateAgain);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void TestsFinishedBeforeTheEndOfRunCheck_AreNotAffected()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Early");
        Assert.Null(watchdog.TestFinished("A.Early"));
        watchdog.TestStarting("A.Final");

        Assert.Null(watchdog.EndOfRunFailure("A.Final"));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void CollectGarbageIfNeeded_WhenReadingTheMemoryAfterwardsThrows_RecordsTheErrorAndKeepsSampling()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000, onCollect: () => _throwOnNextRead = true);
        _current = 900 * Megabyte;

        bool collected = watchdog.CollectGarbageIfNeeded();
        string? wholeRun = watchdog.WholeRunFailure();

        Assert.True(collected);
        Assert.Equal([new CollectionRecord(900 * Megabyte, null)], watchdog.Collections);
        Assert.NotNull(wholeRun);
        Assert.Contains(
            "Reading the memory after a garbage collection of the sampler failed: probe read",
            wholeRun,
            StringComparison.Ordinal
        );
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void CollectGarbageIfNeeded_WhenTheCollectionThrows_RecordsTheErrorAndKeepsSampling()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000, onCollect: static () => throw new OutOfMemoryException("probe"));
        _current = 900 * Megabyte;

        bool collected = watchdog.CollectGarbageIfNeeded();
        _peak = 1001 * Megabyte;
        watchdog.Sample();
        string? wholeRun = watchdog.WholeRunFailure();

        Assert.False(collected);
        Assert.True(watchdog.Breached);
        Assert.NotNull(wholeRun);
        Assert.Contains("The garbage collection of the sampler failed: probe", wholeRun, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void StopJudging_BeforeTheEndSnapshot_IgnoresWhatTheSnapshotAdds()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Final");
        _peak = 90 * Megabyte;

        Assert.Null(watchdog.EndOfRunFailure("A.Final"));
        _peak = 190 * Megabyte;

        Assert.Null(watchdog.TestFinished("A.Final"));
        Assert.False(watchdog.Breached);
        Assert.Equal(190 * Megabyte, watchdog.PeakBytes);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void EndOfRunFailure_JudgesTheRunBeforeItStopsJudging()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Final");
        _peak = 150 * Megabyte;

        string? failure = watchdog.EndOfRunFailure("A.Final");

        Assert.NotNull(failure);
        Assert.Contains("test peak 150 MB at the breach", failure, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void BreachMessage_ReportsTheBudgetAndProfileOfTheBreach_NotOfALaterWidening()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 100);
        watchdog.TestStarting("A.Breaks");
        _peak = 130 * Megabyte;
        watchdog.Sample();

        watchdog.EnterLargeProfile(900 * Megabyte);
        string? failure = watchdog.TestFinished("A.Breaks");

        Assert.NotNull(failure);
        Assert.Contains("budget 100 MB (default profile)", failure, StringComparison.Ordinal);
        Assert.DoesNotContain("large profile", failure, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void MemoryTheTestsKeepAlive_StaysAfterTheCollection_AndIsStillABreach()
    {
        // A leak: the collection frees nothing, so the memory climbs past the budget
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        watchdog.TestStarting("A.Leaks");

        foreach (long megabytes in new long[] { 700, 850, 950, 1001 })
        {
            _current = megabytes * Megabyte;
            _peak = Math.Max(_peak, _current);
            watchdog.Sample();
            watchdog.CollectGarbageIfNeeded();
            _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        }

        string? failure = watchdog.TestFinished("A.Leaks");

        Assert.True(_collections >= 3);
        Assert.NotNull(failure);
        Assert.Contains("A.Leaks", failure, StringComparison.Ordinal);
        Assert.Contains("test peak 1001 MB at the breach", failure, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void BreachMessage_ReportsThePeakAtTheBreach_NotWhatTheSnapshotAdded()
    {
        var watchdog = new MemoryWatchdog(
            "Fixture",
            100 * Megabyte,
            Metric,
            () => _peak,
            static () => 0,
            static () => "Heap snapshot: probe.gcdump.",
            TimeSpan.FromSeconds(30)
        );
        watchdog.TestStarting("A.Breaks");

        _peak = 130 * Megabyte;
        watchdog.Sample();

        // The snapshot tool raises the private memory of the process while it works, before the test reports
        _peak = 700 * Megabyte;
        string? failure = watchdog.TestFinished("A.Breaks");

        Assert.NotNull(failure);
        Assert.Contains("test peak 130 MB at the breach", failure, StringComparison.Ordinal);
        Assert.DoesNotContain("test peak 700 MB", failure, StringComparison.Ordinal);
        Assert.Contains("Heap snapshot: probe.gcdump.", failure, StringComparison.Ordinal);
        Assert.EndsWith(
            " The peak is 700 MB by now, 570 MB above the peak of the breach (the snapshot and the tests running since).",
            failure,
            StringComparison.Ordinal
        );
    }

    // Tests that each leave 200 MB of garbage on top of 300 MB of live memory, sampled the way the test host does:
    // sample, then collect. Returns whether the budget of 1000 MB was breached
    private bool RunChurn(bool collect)
    {
        long garbage = 0;
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000, onCollect: () =>
            {
                garbage = 0;
                _current = 300 * Megabyte;
            }
        );
        watchdog.TestStarting("A.Churns");
        for (int step = 0; step < 6; step++)
        {
            garbage += 200 * Megabyte;
            _current = 300 * Megabyte + garbage;
            _peak = Math.Max(_peak, _current);
            watchdog.Sample();
            if (collect)
            {
                watchdog.CollectGarbageIfNeeded();
            }

            _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        }

        return watchdog.TestFinished("A.Churns") is not null;
    }

    private MemoryWatchdog Create(long budgetMegabytes, Action? onCollect = null) =>
        new(
            "Fixture",
            budgetMegabytes * Megabyte,
            Metric,
            () => _peak,
            static () => 0,
            readCurrentBytes: () =>
            {
                if (_throwOnNextRead)
                {
                    _throwOnNextRead = false;
                    throw new IOException("probe read");
                }

                return _current;
            },
            collectGarbage: () =>
            {
                _collections++;
                onCollect?.Invoke();
            },
            readClockMilliseconds: () => _clock
        );
}
