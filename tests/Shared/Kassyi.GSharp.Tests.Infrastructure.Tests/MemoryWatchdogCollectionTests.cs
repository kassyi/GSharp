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
        _clock = 4_000 + MemoryWatchdog.CollectIntervalMilliseconds - 1;

        Assert.False(watchdog.CollectGarbageIfNeeded());
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void LargeProfile_CollectsOnceWhenItIsEntered_WhateverTheCurrentMemory()
    {
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000);
        _current = Megabyte;

        watchdog.EnterLargeProfile(5000 * Megabyte);
        watchdog.EnterLargeProfile(5000 * Megabyte);

        Assert.Equal(1, _collections);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Garbage_CollectedBeforeTheBudget_IsNoBreach()
    {
        // The sampler of the test host: sample, then collect when the process holds more than 80 % of the budget
        MemoryWatchdog watchdog = Create(budgetMegabytes: 1000, onCollect: () => _current = 300 * Megabyte);
        watchdog.TestStarting("A.Churns");

        foreach (long megabytes in new long[] { 400, 700, 850, 990 })
        {
            _current = megabytes * Megabyte;
            _peak = Math.Max(_peak, _current);
            watchdog.Sample();
            watchdog.CollectGarbageIfNeeded();
            _clock += MemoryWatchdog.CollectIntervalMilliseconds;
        }

        Assert.Null(watchdog.TestFinished("A.Churns"));
        Assert.Null(watchdog.WholeRunFailure());
        Assert.Equal(2, _collections);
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
        MemoryWatchdog? watchdog = null;
        watchdog = new MemoryWatchdog(
            "Fixture",
            100 * Megabyte,
            Metric,
            () => _peak,
            static () => 0,
            () =>
            {
                // The snapshot tool raises the private memory of the process while it works; the sampler sees it
                _peak = 700 * Megabyte;
                watchdog?.Sample();
                return "Heap snapshot: probe.gcdump.";
            },
            TimeSpan.FromSeconds(30)
        );
        watchdog.TestStarting("A.Breaks");

        _peak = 130 * Megabyte;
        watchdog.Sample();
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

    private MemoryWatchdog Create(long budgetMegabytes, Action? onCollect = null) =>
        new(
            "Fixture",
            budgetMegabytes * Megabyte,
            Metric,
            () => _peak,
            static () => 0,
            readCurrentBytes: () => _current,
            collectGarbage: () =>
            {
                _collections++;
                onCollect?.Invoke();
            },
            readClockMilliseconds: () => _clock
        );
}
