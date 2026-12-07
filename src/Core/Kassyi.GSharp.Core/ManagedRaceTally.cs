namespace Kassyi.GSharp.Core;

/// <summary>
/// The reports of the race entries while it is set, for the tests that check that the generated code reports every
/// access. Nothing sets it outside the tests; the cost of the check is one load of a static field per report.
/// </summary>
internal sealed class ManagedRaceTally
{
    private readonly List<ManagedRaceReport> _reports = [];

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

    internal void Record(in ManagedRaceReport report)
    {
        lock (_reports)
        {
            _reports.Add(report);
        }
    }
}
