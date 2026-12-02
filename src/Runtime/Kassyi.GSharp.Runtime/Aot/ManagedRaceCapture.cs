namespace Kassyi.GSharp.Runtime.Aot;

/// <summary>
/// Collects the reports that the managed path makes to the race entries (<see cref="ManagedGpuContext"/>), so that the
/// tests can check that the generated code reports every access it makes: the number of reads, writes and atomic
/// operations of a launch, and the site of each. The tests of the runtime reach it through the runtime's
/// InternalsVisibleTo. Only one capture can be set at a time in the process, so a test that uses one runs in the
/// collection of the tests that change global state.
/// </summary>
internal sealed class ManagedRaceCapture : IDisposable
{
    private readonly ManagedRaceTally _tally = new();

    private ManagedRaceCapture()
    {
    }

    /// <summary>The reports so far, in the order they arrived.</summary>
    public ManagedRaceReport[] Reports => _tally.Snapshot();

    /// <summary>The number of reports of <paramref name="kind"/> so far.</summary>
    /// <param name="kind">The entry.</param>
    /// <returns>The count.</returns>
    public int Count(ManagedRaceAccessKind kind)
    {
        var count = 0;
        foreach (var report in Reports)
        {
            if (report.Kind == kind)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Starts collecting the reports of every launch in the process until the capture is disposed.</summary>
    /// <returns>The capture.</returns>
    /// <exception cref="InvalidOperationException">Another capture is set.</exception>
    public static ManagedRaceCapture Begin()
    {
        var capture = new ManagedRaceCapture();
        if (Interlocked.CompareExchange(ref s_current, capture, null) is not null)
        {
            throw new InvalidOperationException("Another race capture is set.");
        }

        ManagedRaceTally.Current = capture._tally;
        return capture;
    }

    /// <summary>The place in the user's source of the access with the site number <paramref name="site"/>.</summary>
    /// <param name="site">The site number a report carries.</param>
    /// <param name="place">The registered site.</param>
    /// <returns>Whether a table registered the site.</returns>
    public static bool TryGetSite(int site, out ManagedRaceSite place) =>
        ManagedGpuContext.TryGetRaceSite(site, out place);

    /// <inheritdoc />
    public void Dispose()
    {
        ManagedRaceTally.Current = null;
        Interlocked.CompareExchange(ref s_current, null, this);
    }

    private static ManagedRaceCapture? s_current;
}
