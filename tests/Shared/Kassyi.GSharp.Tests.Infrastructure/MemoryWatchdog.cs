#nullable enable
using System.Globalization;

namespace Kassyi.GSharp.Tests.Infrastructure;

/// <summary>
/// Tracks the memory peak of a test host against its budget and decides which tests a breach fails.
/// </summary>
/// <remarks>
/// The first sample above the budget records the tests running at that moment; each of them fails when it finishes.
/// When the reading is a high-water mark kept by the kernel (Windows), the test that caused the growth is always among
/// them: either a sample sees the breach while it runs, or its own <see cref="TestFinished"/> sample does. When it is
/// a current value (Linux, see <see cref="ProcessMemory"/>), the peak is the maximum of the samples, and growth that
/// is released again between two samples is not seen. Growth outside any test (fixture construction, disposal) is
/// reported by <see cref="WholeRunFailure"/>.
/// <para>
/// Garbage the tests leave behind is not a leak, and the peak never falls, so the watchdog collects it before it
/// counts: the sampler calls <see cref="CollectGarbageIfNeeded"/>. The breach is still judged on the peak, which
/// holds what the process really committed, as the memory the shared machine had to give. Garbage that grows past the
/// budget between two collections is therefore a breach, while memory that tests keep alive stays after every
/// collection and is caught as before. The message reports the peak at the moment of the breach, not what a memory
/// snapshot added afterwards.
/// </para>
/// </remarks>
/// <param name="assemblyName">The test assembly name, shown in failure messages.</param>
/// <param name="budgetBytes">The budget in bytes; <c>0</c> when the assembly has no budget.</param>
/// <param name="peakMetricName">The name of the metric <paramref name="readPeakBytes"/> returns.</param>
/// <param name="readPeakBytes">Reads the memory of the process: a high-water mark, or a current value whose maximum
/// over the samples is the peak.</param>
/// <param name="readGcHeapBytes">Reads the current managed heap size.</param>
/// <param name="collectSnapshot">Writes a memory snapshot and describes it in one sentence; started once, on the first
/// breach.</param>
/// <param name="snapshotWait">How long a failing test waits for the snapshot before reporting without it.</param>
/// <param name="readCurrentBytes">Reads the memory the process holds now, in the unit of
/// <paramref name="readPeakBytes"/>; with <paramref name="collectGarbage"/>, it decides when to collect.</param>
/// <param name="collectGarbage">Runs a blocking compacting collection of the whole managed heap.</param>
/// <param name="readClockMilliseconds">Reads a monotonic clock in milliseconds, for the interval between
/// collections; <see cref="Environment.TickCount64"/> by default.</param>
public sealed class MemoryWatchdog(
    string assemblyName,
    long budgetBytes,
    string peakMetricName,
    Func<long> readPeakBytes,
    Func<long> readGcHeapBytes,
    Func<string>? collectSnapshot = null,
    TimeSpan snapshotWait = default,
    Func<long>? readCurrentBytes = null,
    Action? collectGarbage = null,
    Func<long>? readClockMilliseconds = null)
{
    /// <summary>
    /// The share of the budget, in percent, above which the current memory makes the sampler collect garbage.
    /// </summary>
    public const int CollectThresholdPercent = 80;

    /// <summary>
    /// The least time between two collections of the sampler, in milliseconds.
    /// </summary>
    public const long CollectIntervalMilliseconds = 10_000;

    /// <summary>
    /// The share of the budget, in percent, that the current memory must grow by after a collection before the next
    /// one: a collection does not shrink the commit, so without it the sampler would collect every interval once the
    /// process is above the threshold.
    /// </summary>
    public const int CollectRegrowthPercent = 5;

    private const long BytesPerMegabyte = 1024 * 1024;
    private const string DefaultProfile = "default";
    private const string StressProfile = "stress";
    private const string LargeProfile = "large";
    private const int TopGrowthCount = 20;
    private const int TopGrowthInMessage = 5;

    private readonly object _gate = new();
    private readonly Dictionary<string, int> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _peakAtStart = new(StringComparer.Ordinal);
    private readonly List<PeakGrowth> _topGrowth = [];
    private HashSet<string>? _unreported;
    private string _runningAtBreach = string.Empty;
    private long _peakBytes;
    private long _gcPeakBytes;
    private long _breachPeakBytes;
    private long _breachGcPeakBytes;
    private long? _lastCollectMilliseconds;
    private long? _minCurrentSinceCollection;
    private bool _judging = true;
    private readonly HashSet<string> _startedAfterEnd = new(StringComparer.Ordinal);
    private readonly List<CollectionRecord> _collections = [];
    private long _breachBudgetBytes;
    private string _breachProfile = DefaultProfile;
    private long _gcHeapBytes;
    private long _testsStarted;
    private string? _error;
    private Task<string>? _snapshot;
    private long _budgetBytes = budgetBytes;
    private string _profile = DefaultProfile;

    /// <summary>
    /// Gets the budget in bytes; <c>0</c> when the assembly has no budget.
    /// </summary>
    public long BudgetBytes
    {
        get
        {
            lock (_gate)
            {
                return _budgetBytes;
            }
        }
    }

    /// <summary>
    /// Gets the budget profile in use: <c>large</c> once a LargeMemory test has started, <c>stress</c> once a Stress
    /// or Benchmark test has started, otherwise <c>default</c>.
    /// </summary>
    public string Profile
    {
        get
        {
            lock (_gate)
            {
                return _profile;
            }
        }
    }

    /// <summary>
    /// Switches to the budget of runs that include Stress or Benchmark tests, before the first of them starts.
    /// </summary>
    /// <param name="stressBudgetBytes">The stress budget in bytes; a value not above the current budget keeps
    /// it.</param>
    public void EnterStressProfile(long stressBudgetBytes)
    {
        lock (_gate)
        {
            // The profile only widens: a later Stress test does not narrow the budget of a LargeMemory test back
            if (_profile != DefaultProfile)
            {
                return;
            }

            _profile = StressProfile;
            Widen(stressBudgetBytes);
        }
    }

    /// <summary>
    /// Switches to the budget of a LargeMemory test, whose peak is set by the size it tests, before the first of them
    /// starts. It follows the stress profile and is never narrowed back.
    /// </summary>
    /// <param name="largeBudgetBytes">The large budget in bytes; a value not above the current budget keeps it.</param>
    public void EnterLargeProfile(long largeBudgetBytes)
    {
        lock (_gate)
        {
            if (_profile == LargeProfile)
            {
                return;
            }

            _profile = LargeProfile;
            Widen(largeBudgetBytes);
        }
    }

    /// <summary>
    /// Takes a sample, checks the whole run (<see cref="WholeRunFailure"/>), and then stops recording breaches: the
    /// final check calls it before it takes the end-of-run memory snapshot, whose tool raises the private memory of
    /// the process after the budget was checked.
    /// </summary>
    /// <remarks>
    /// Nothing is lost by it when the final check runs last and alone: it is a test of a collection that
    /// <see cref="MemoryBudgetCollectionOrderer"/> puts after every other one (<c>DisableParallelization</c> in
    /// <c>MemoryBudgetHooks.cs</c>), and what comes after is the snapshot. The call checks the "alone": when another
    /// test is still between <see cref="TestStarting"/> and <see cref="TestFinished"/>, it reports a failure. A breach
    /// recorded earlier stays.
    /// </remarks>
    /// <returns>The failure message of <see cref="WholeRunFailure"/>.</returns>
    /// <param name="finalTestName">The name of the final check itself, as it is reported to
    /// <see cref="TestStarting"/>; it is the one test allowed to be in flight.</param>
    public string? EndOfRunFailure(string finalTestName)
    {
        string? failure = WholeRunFailure();
        string? others;
        lock (_gate)
        {
            _judging = false;

            // The caller is registered by the tracking hook of the assembly (TestStarting before its body, and
            // TestFinished removes the entry when its count reaches 0); any other entry means the run is not over and
            // its growth goes unjudged. A second copy of the caller's name is another test with that name
            var names = new List<string>();
            foreach (KeyValuePair<string, int> running in _running)
            {
                int remaining = running.Key == finalTestName ? running.Value - 1 : running.Value;
                if (remaining > 0)
                {
                    names.Add(running.Key);
                }
            }

            names.Sort(StringComparer.Ordinal);
            others = names.Count > 0
                ? $"The final memory check of {assemblyName} ran while other tests were still running: "
                    + $"{string.Join(", ", names)}."
                : null;
        }

        return failure is null ? others : others is null ? failure : failure + " " + others;
    }

    /// <summary>
    /// Gets the collections the sampler ran, in order, with the memory before and after each.
    /// </summary>
    public IReadOnlyList<CollectionRecord> Collections
    {
        get
        {
            lock (_gate)
            {
                return _collections.ToArray();
            }
        }
    }

    /// <summary>
    /// Collects the garbage of the managed heap when the process holds more than <see cref="CollectThresholdPercent"/>
    /// percent of the budget now, the last collection is at least <see cref="CollectIntervalMilliseconds"/> ago, and
    /// the memory has grown by <see cref="CollectRegrowthPercent"/> percent of the budget since the lowest value any
    /// sample took after it. Close to the budget the growth asked for is half of what is left below it, so the next
    /// collection stays reachable, and a commit that does not grow is not collected again.
    /// </summary>
    /// <remarks>
    /// A collection that fails is recorded as an error of the watchdog (<see cref="WholeRunFailure"/> reports it) and
    /// the sampling goes on. While it runs, every managed thread is suspended and the sampler takes no sample, so on
    /// Linux, where the peak is the largest sample, native allocations of that window are not seen.
    /// </remarks>
    /// <returns><see langword="true"/> when it collected.</returns>
    public bool CollectGarbageIfNeeded()
    {
        if (collectGarbage is null || readCurrentBytes is null)
        {
            return false;
        }

        long current = readCurrentBytes();
        long now = ClockMilliseconds();
        lock (_gate)
        {
            // Every sample lowers the floor, also one taken inside the interval or below the threshold: a decommit
            // there is a fall of the commit that later growth is measured from
            if (_minCurrentSinceCollection is { } floor && current < floor)
            {
                _minCurrentSinceCollection = current;
            }

            if (_budgetBytes <= 0 || current * 100 <= _budgetBytes * CollectThresholdPercent)
            {
                return false;
            }

            if (_lastCollectMilliseconds is { } last && now - last < CollectIntervalMilliseconds)
            {
                return false;
            }

            // The collection did not shrink the commit, so only memory that grew since it can hold new garbage; a
            // commit that did not grow cannot breach the budget, whatever a collection frees
            if (_minCurrentSinceCollection is { } lowest && current < lowest + RequiredGrowth(lowest))
            {
                return false;
            }

            // Claimed before the collection, which takes seconds: a second caller does not start another one
            _lastCollectMilliseconds = now;
        }

        try
        {
            collectGarbage();
        }
        catch (Exception ex)
        {
            // Recorded, not swallowed: the whole-run check fails with it, and the budget sampling goes on
            RecordError($"The garbage collection of the sampler failed: {ex.Message}");
            return false;
        }

        long finished = ClockMilliseconds();
        long? afterBytes = null;
        try
        {
            afterBytes = readCurrentBytes();
        }
        catch (Exception ex)
        {
            // The collection ran; only its result is unknown, so the floor assumes no shrink and the report says
            // that the value is unknown
            RecordError($"Reading the memory after a garbage collection of the sampler failed: {ex.Message}");
        }

        lock (_gate)
        {
            _lastCollectMilliseconds = finished;
            _minCurrentSinceCollection = afterBytes ?? current;
            _collections.Add(new CollectionRecord(current, afterBytes));
        }

        return true;
    }

    // The growth of the commit that allows the next collection, from the lowest commit since the last one: the margin,
    // and half of what is left below the budget when that is less, so that it is still reachable close to the budget
    private long RequiredGrowth(long lowest)
    {
        long margin = _budgetBytes * CollectRegrowthPercent / 100;
        long room = _budgetBytes - lowest;
        return room > 0 ? Math.Min(margin, room / 2) : margin;
    }

    private long ClockMilliseconds() => readClockMilliseconds?.Invoke() ?? Environment.TickCount64;

    // The peak never falls, so a smaller budget would fail tests for growth the previous budget allowed
    private void Widen(long budgetBytes)
    {
        if (budgetBytes > _budgetBytes && _budgetBytes > 0)
        {
            _budgetBytes = budgetBytes;
        }
    }

    /// <summary>
    /// Gets the highest peak seen so far, in bytes.
    /// </summary>
    public long PeakBytes
    {
        get
        {
            lock (_gate)
            {
                return _peakBytes;
            }
        }
    }

    /// <summary>
    /// Gets the highest managed heap size seen so far, in bytes.
    /// </summary>
    public long GcPeakBytes
    {
        get
        {
            lock (_gate)
            {
                return _gcPeakBytes;
            }
        }
    }

    /// <summary>
    /// Gets the number of tests started so far; <c>0</c> in a process that loads a test assembly without running its
    /// tests.
    /// </summary>
    public long TestsStarted
    {
        get
        {
            lock (_gate)
            {
                return _testsStarted;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the peak has exceeded the budget.
    /// </summary>
    public bool Breached
    {
        get
        {
            lock (_gate)
            {
                return _unreported is not null;
            }
        }
    }

    /// <summary>
    /// Takes one sample and records a breach when the peak exceeds the budget for the first time.
    /// </summary>
    public void Sample()
    {
        long peak = readPeakBytes();
        long gcHeap = readGcHeapBytes();
        lock (_gate)
        {
            _peakBytes = Math.Max(_peakBytes, peak);
            _gcPeakBytes = Math.Max(_gcPeakBytes, gcHeap);
            _gcHeapBytes = gcHeap;
            if (!_judging || _unreported is not null || _budgetBytes <= 0 || _peakBytes <= _budgetBytes)
            {
                return;
            }

            _breachPeakBytes = _peakBytes;
            _breachBudgetBytes = _budgetBytes;
            _breachProfile = _profile;
            _breachGcPeakBytes = _gcPeakBytes;
            var names = new List<string>(_running.Keys);
            names.Sort(StringComparer.Ordinal);
            _unreported = new HashSet<string>(names, StringComparer.Ordinal);
            _runningAtBreach = names.Count == 0 ? "none (the breach happened between tests)" : string.Join(", ", names);
            _snapshot = collectSnapshot is null ? null : Task.Run(collectSnapshot);
        }
    }

    /// <summary>
    /// Gets the tests that raised the peak the most, largest first (at most 20).
    /// </summary>
    /// <remarks>
    /// The growth is the rise of the peak (on Linux the largest sample) between the start and the end of a test. Under parallel execution
    /// it includes what the tests running beside it allocated, so it names candidates rather than proving a cause.
    /// </remarks>
    public IReadOnlyList<PeakGrowth> TopGrowth
    {
        get
        {
            lock (_gate)
            {
                return _topGrowth.ToArray();
            }
        }
    }

    /// <summary>
    /// Records that a test started, after taking a sample.
    /// </summary>
    /// <param name="testName">The test name.</param>
    public void TestStarting(string testName)
    {
        Sample();
        lock (_gate)
        {
            _testsStarted++;
            if (!_judging)
            {
                // Judging stopped at the end-of-run check: this test's growth is not judged, which must not pass silently
                _startedAfterEnd.Add(testName);
            }

            _peakAtStart[testName] = _peakBytes;
            _running[testName] = _running.TryGetValue(testName, out int count) ? count + 1 : 1;
        }
    }

    /// <summary>
    /// Records that a test finished, after taking a sample.
    /// </summary>
    /// <param name="testName">The test name.</param>
    /// <returns>The failure message when the test was running at the breach and has not reported it yet; otherwise <see
    /// langword="null"/>.</returns>
    public string? TestFinished(string testName)
    {
        Sample();
        string? message;
        lock (_gate)
        {
            if (_peakAtStart.TryGetValue(testName, out long peakAtStart))
            {
                RecordGrowth(new PeakGrowth(testName, _peakBytes - peakAtStart, _gcHeapBytes));
            }

            if (_running.TryGetValue(testName, out int count))
            {
                if (count <= 1)
                {
                    _running.Remove(testName);
                    _peakAtStart.Remove(testName);
                }
                else
                {
                    _running[testName] = count - 1;
                }
            }

            message = _unreported?.Remove(testName) == true ? BreachMessage() : null;
            if (_startedAfterEnd.Remove(testName))
            {
                string late = $"The test {testName} started after the final memory check of {assemblyName}, which "
                    + "stopped judging: the final check must run after every other test (see MemoryBudgetCollectionOrderer).";
                message = message is null ? late : message + " " + late;
            }
        }

        return message is null ? null : message + DescribeSnapshot();
    }

    /// <summary>
    /// Records an error that stopped the sampling, reported by <see cref="WholeRunFailure"/>.
    /// </summary>
    /// <param name="message">The error message.</param>
    public void RecordError(string message)
    {
        lock (_gate)
        {
            _error ??= message;
        }
    }

    /// <summary>
    /// Takes a sample and checks the whole run so far.
    /// </summary>
    /// <returns>The failure message when the peak exceeded the budget, the assembly has no budget, or sampling failed;
    /// otherwise <see langword="null"/>.</returns>
    public string? WholeRunFailure()
    {
        Sample();
        string? breach;
        lock (_gate)
        {
            if (_error is not null)
            {
                return $"The memory budget watchdog of {assemblyName} failed: {_error}";
            }

            if (_budgetBytes <= 0)
            {
                return $"{assemblyName} has no memory budget. Add '{assemblyName}: <MB>' to "
                    + $"{MemoryBudgetFile.RelativePath} (see .agents/rules/test-execution.md). {Describe()}";
            }

            breach = _unreported is null ? null : BreachMessage();
        }

        return breach is null ? null : breach + DescribeSnapshot();
    }

    // Waits outside the lock, so that the sampler and the other tests go on while the snapshot is written
    private string DescribeSnapshot()
    {
        Task<string>? snapshot;
        lock (_gate)
        {
            snapshot = _snapshot;
        }

        if (snapshot is null)
        {
            return string.Empty;
        }

        try
        {
            return snapshot.Wait(snapshotWait)
                ? " " + snapshot.Result + DescribeSnapshotGrowth()
                : $" The memory snapshot did not finish in {snapshotWait.TotalSeconds:0} s.{DescribeSnapshotGrowth()}";
        }
        catch (AggregateException ex)
        {
            return $" The memory snapshot failed: {ex.InnerException?.Message ?? ex.Message}";
        }
    }

    // The snapshot tool raises the private memory of the process by hundreds of MB: keep that apart from the peak the
    // breach was seen at, which the message states first
    private string DescribeSnapshotGrowth()
    {
        lock (_gate)
        {
            long growth = _peakBytes - _breachPeakBytes;
            return growth > 0
                ? $" The peak is {Megabytes(_peakBytes)} MB by now, {Megabytes(growth)} MB above the peak of the "
                    + "breach (the snapshot and the tests running since)."
                : string.Empty;
        }
    }

    /// <summary>
    /// Describes the peaks and the budget in one sentence.
    /// </summary>
    /// <returns>The description.</returns>
    public string Describe()
    {
        lock (_gate)
        {
            string budget = _budgetBytes > 0 ? $"budget {Megabytes(_budgetBytes)} MB ({Profile} profile)" : "no budget";
            return $"{peakMetricName} {Megabytes(_peakBytes)} MB, GC heap peak {Megabytes(_gcPeakBytes)} MB, {budget}.";
        }
    }

    // The peaks as they were when the breach was seen; a snapshot taken for the report raises them afterwards
    private string DescribeAtBreach() =>
        $"{peakMetricName} {Megabytes(_breachPeakBytes)} MB at the breach, GC heap peak "
        + $"{Megabytes(_breachGcPeakBytes)} MB, budget {Megabytes(_breachBudgetBytes)} MB ({_breachProfile} profile).";

    private void RecordGrowth(PeakGrowth growth)
    {
        if (growth.GrowthBytes <= 0)
        {
            return;
        }

        int index = 0;
        while (index < _topGrowth.Count && _topGrowth[index].GrowthBytes >= growth.GrowthBytes)
        {
            index++;
        }

        if (index == _topGrowth.Count)
        {
            if (_topGrowth.Count < TopGrowthCount)
            {
                _topGrowth.Add(growth);
            }

            return;
        }

        _topGrowth.Insert(index, growth);
        if (_topGrowth.Count > TopGrowthCount)
        {
            _topGrowth.RemoveAt(TopGrowthCount);
        }
    }

    private string BreachMessage() =>
        $"The test host of {assemblyName} exceeded its memory budget: {DescribeAtBreach()} "
        + $"Tests running when the breach was seen: {_runningAtBreach}. "
        + $"Largest growth of the peak during a test: {DescribeTopGrowth()}. "
        + $"Budgets are in {MemoryBudgetFile.RelativePath} (see .agents/rules/test-execution.md).";

    private string DescribeTopGrowth()
    {
        if (_topGrowth.Count == 0)
        {
            return "none";
        }

        var parts = new List<string>(TopGrowthInMessage);
        for (int i = 0; i < _topGrowth.Count && i < TopGrowthInMessage; i++)
        {
            PeakGrowth growth = _topGrowth[i];
            string gcHeap = Megabytes(growth.GcHeapBytes);
            parts.Add($"{growth.TestName} +{Megabytes(growth.GrowthBytes)} MB (GC heap {gcHeap} MB)");
        }

        return string.Join(", ", parts);
    }

    private static string Megabytes(long bytes) =>
        (bytes / BytesPerMegabyte).ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// One collection of the sampler.
/// </summary>
/// <param name="BeforeBytes">The memory the process held when the collection started, in bytes.</param>
/// <param name="AfterBytes">The memory the process held when it ended, in bytes; <see langword="null"/> when reading
/// it failed.</param>
public readonly record struct CollectionRecord(long BeforeBytes, long? AfterBytes);

/// <summary>
/// The rise of the memory peak during one test.
/// </summary>
/// <param name="TestName">The test name.</param>
/// <param name="GrowthBytes">The rise of the peak between the start and the end of the test, in bytes.</param>
/// <param name="GcHeapBytes">The managed heap size at the end of the test, in bytes.</param>
public readonly record struct PeakGrowth(string TestName, long GrowthBytes, long GcHeapBytes);
