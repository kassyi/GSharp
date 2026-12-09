namespace Kassyi.GSharp.Core;

/// <summary>
/// The reports of the race entries while it is set, for the tests that check that the generated code reports every
/// access. Nothing sets it outside the tests; the cost of the check is one load of a static field per report.
/// </summary>
internal sealed class ManagedRaceTally
{
    private readonly List<ManagedRaceReport> _reports = [];
    private readonly List<ManagedRaceRange[]> _launches = [];
    private readonly List<int> _reportReleases = [];
    private readonly List<ManagedRaceLaunchStats> _launchEnds = [];
    private int _blockStarts;
    private int _barrierReleases;

    private static volatile ManagedRaceTally? s_current;

    /// <summary>The tally that receives the reports, or null.</summary>
    internal static ManagedRaceTally? Current
    {
        get => s_current;
        set => s_current = value;
    }

    /// <summary>A copy of the reports so far, in the order they arrived.</summary>
    public ManagedRaceReport[] Snapshot()
    {
        lock (_reports)
        {
            return [.. _reports];
        }
    }

    /// <summary>How many barrier releases had happened when each report arrived, in the order of <see cref="Snapshot"/>.</summary>
    public int[] ReportReleases()
    {
        lock (_reports)
        {
            return [.. _reportReleases];
        }
    }

    /// <summary>The ranges each grid was started with, in the order the grids started.</summary>
    public ManagedRaceRange[][] LaunchRanges()
    {
        lock (_reports)
        {
            return [.. _launches];
        }
    }

    /// <summary>What the detector held when each grid ended, in the order the grids ended.</summary>
    public ManagedRaceLaunchStats[] LaunchEnds()
    {
        lock (_reports)
        {
            return [.. _launchEnds];
        }
    }

    /// <summary>
    /// How many times a block has started running: a launch that synchronizes the grid starts each block once per grid
    /// phase.
    /// </summary>
    public int BlockStarts => Volatile.Read(ref _blockStarts);

    /// <summary>How many times a block barrier has released the threads that waited at it.</summary>
    public int BarrierReleases => Volatile.Read(ref _barrierReleases);

    internal void RecordBlockStart() => Interlocked.Increment(ref _blockStarts);

    internal void RecordBarrierRelease() => Interlocked.Increment(ref _barrierReleases);

    internal void RecordLaunchEnd(in ManagedRaceLaunchStats stats)
    {
        lock (_reports)
        {
            _launchEnds.Add(stats);
        }
    }

    internal void RecordRanges(ReadOnlySpan<ManagedRaceRange> ranges)
    {
        lock (_reports)
        {
            _launches.Add(ranges.ToArray());
        }
    }

    internal void Record(in ManagedRaceReport report)
    {
        lock (_reports)
        {
            _reports.Add(report);
            _reportReleases.Add(Volatile.Read(ref _barrierReleases));
        }
    }
}
