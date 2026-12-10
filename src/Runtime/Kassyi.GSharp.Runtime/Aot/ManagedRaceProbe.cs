using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Runtime.Aot;

/// <summary>
/// The window of the tests onto the race detector of the managed path (<c>ManagedRaceDetector</c>, internal to Core): a
/// test registers ranges, advances the epochs and reports accesses, <c>Gpu.SyncWarp</c> arrivals and returns of chosen
/// threads directly, in the order it wants, without a kernel. The tests of the runtime reach it through the runtime's
/// InternalsVisibleTo.
/// </summary>
internal sealed class ManagedRaceProbe
{
    private readonly ManagedRaceDetector _detector = new();

    /// <summary>The thread a report of the detector is attributed to: the smaller thread number of the two accesses.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The thread number.</returns>
    public static int AttributedThreadOf(GpuDataRaceException exception) => exception.AttributedThread;

    /// <summary>The number of threads of the block in x, which a report writes the thread number in.</summary>
    public int BlockDimX
    {
        get => _detector.BlockDimX;
        set => _detector.BlockDimX = value;
    }

    /// <summary>The number of threads of the block in y.</summary>
    public int BlockDimY
    {
        get => _detector.BlockDimY;
        set => _detector.BlockDimY = value;
    }

    /// <summary>The block that a report names.</summary>
    /// <param name="x">The x in the grid.</param>
    /// <param name="y">The y in the grid.</param>
    /// <param name="z">The z in the grid.</param>
    public void SetBlock(int x, int y, int z)
    {
        _detector.BlockIndexX = x;
        _detector.BlockIndexY = y;
        _detector.BlockIndexZ = z;
    }

    /// <summary>The epoch the block is in.</summary>
    public long Epoch => _detector.Epoch;

    /// <summary>Whether a pair of atomic updates that may give another result in another order was met.</summary>
    public bool OrderDependent => _detector.OrderDependent;

    /// <summary>The pages of the shadow that the ranges hold.</summary>
    public int PageCount => _detector.PageCount;

    /// <summary>The extensions taken in this epoch.</summary>
    public int ExtensionCount => _detector.ExtensionCount;

    /// <summary>Empties the extension table, so that a record that names an extension throws when it is next read.</summary>
    public void DropExtensions() => _detector.DropExtensions();

    /// <summary>The bytes of pages and extensions kept for the next launch.</summary>
    public long PooledBytes => _detector.PooledBytes;

    /// <summary>Sets the finder of the places of the sites (the registered sites of the process when not set).</summary>
    /// <param name="resolver">The finder.</param>
    public void SetSiteResolver(Func<int, ManagedRaceSite?> resolver) =>
        _detector.SiteResolver = (int site, out ManagedRaceSite place) =>
        {
            var found = resolver(site);
            place = found.GetValueOrDefault();
            return found.HasValue;
        };

    /// <summary>Starts a launch whose arguments are <paramref name="ranges"/>.</summary>
    /// <param name="ranges">The ranges.</param>
    public void BeginLaunch(params ManagedRaceRange[] ranges) => _detector.BeginLaunch(ranges);

    /// <summary>Ends the launch.</summary>
    public void EndLaunch() => _detector.EndLaunch();

    /// <summary>Registers a region of shared memory.</summary>
    /// <param name="start">The address.</param>
    /// <param name="length">The size in bytes.</param>
    /// <param name="granule">The unit a race is told apart in.</param>
    /// <param name="name">The name of the region for a report; a region without one is numbered in the order of the block's registrations.</param>
    public void RegisterSharedMemory(nint start, nint length, int granule, string name = "") =>
        _detector.RegisterRange(start, length, granule, name, RaceRangeKind.SharedMemory);

    /// <summary>Registers a block of the device heap.</summary>
    /// <param name="start">The address.</param>
    /// <param name="length">The size in bytes.</param>
    public void RegisterHeapBlock(nint start, nint length) =>
        _detector.RegisterRange(start, length, 4, "device heap", RaceRangeKind.DeviceHeap);

    /// <summary>Registers a range of the arguments after the launch began.</summary>
    /// <param name="range">The range.</param>
    public void RegisterArgument(ManagedRaceRange range) =>
        _detector.RegisterRange(range.Start, range.Length, range.ElementSize, range.Name, RaceRangeKind.Argument);

    /// <summary>Drops the range that was registered at <paramref name="start"/>.</summary>
    /// <param name="start">The address.</param>
    public void UnregisterRange(nint start) => _detector.UnregisterRange(start);

    /// <summary>Moves a range to the copy that replaces it, with what is remembered of its elements.</summary>
    /// <param name="oldStart">The address of the range.</param>
    /// <param name="newStart">The address of the copy.</param>
    /// <param name="newLength">The size of the copy in bytes.</param>
    public void ReplaceRange(nint oldStart, nint newStart, nint newLength) =>
        _detector.ReplaceRange(oldStart, newStart, newLength);

    /// <summary>Starts the epoch of a block.</summary>
    public void BeginBlock() => _detector.BeginBlock();

    /// <summary>The block barrier released the waiting threads.</summary>
    public void Barrier() => _detector.Barrier();

    /// <summary>Sets the epoch.</summary>
    /// <param name="epoch">The epoch.</param>
    public void ForceEpoch(long epoch) => _detector.ForceEpoch(epoch);

    /// <summary>Reports a plain read.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="address">The address.</param>
    /// <param name="size">The size in bytes.</param>
    /// <param name="site">The site.</param>
    public void Read(int tid, nint address, int size, int site = 0) => _detector.Read(tid, address, size, site);

    /// <summary>Reports a plain write.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="address">The address.</param>
    /// <param name="size">The size in bytes.</param>
    /// <param name="site">The site.</param>
    public void Write(int tid, nint address, int size, int site = 0) => _detector.Write(tid, address, size, site);

    /// <summary>Reports an atomic operation.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="address">The address.</param>
    /// <param name="size">The size of the operand in bytes.</param>
    /// <param name="family">The kind of the operation.</param>
    /// <param name="operand">The operand.</param>
    /// <param name="operand2">The second operand of a compare-and-swap.</param>
    /// <param name="usesResult">Whether the code uses the result.</param>
    /// <param name="site">The site.</param>
    public void Atomic(int tid, nint address, int size, ManagedRaceAtomicFamily family, ulong operand = 0,
        ulong operand2 = 0, bool usesResult = false, int site = 0) =>
        _detector.Atomic(tid, address, size, family, operand, operand2, usesResult, site);

    /// <summary>Reports an atomic read.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="address">The address.</param>
    /// <param name="size">The size in bytes.</param>
    /// <param name="site">The site.</param>
    public void AtomicRead(int tid, nint address, int size, int site = 0) =>
        _detector.Atomic(tid, address, size, ManagedRaceAtomicFamily.Load, 0, 0, true, site);

    /// <summary>A thread arrives at a <c>Gpu.SyncWarp</c>.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="slot">The arrival slot of the call.</param>
    public void Arrive(int tid, int slot) => _detector.Arrive(tid, slot);

    /// <summary>A thread returns from a <c>Gpu.SyncWarp</c>.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="slots">The arrival slots of the lanes of the call.</param>
    public void Join(int tid, params int[] slots) => _detector.Join(tid, slots);

    /// <summary>Allocates the arrays of the clocks that <c>Gpu.SyncWarp</c> needs.</summary>
    public void EnsureWarpArrays() => _detector.EnsureWarpArrays();

    /// <summary>
    /// A <c>Gpu.SyncWarp</c> of the lanes <paramref name="threads"/>: every one arrives, then every one returns.
    /// </summary>
    /// <param name="slot">The arrival slot the call uses for the lane with the number <c>t</c>: <c>slot + t</c>.</param>
    /// <param name="threads">The threads of the call.</param>
    public void SyncWarp(int slot, params int[] threads)
    {
        var slots = new int[threads.Length];
        for (var i = 0; i < threads.Length; i++)
        {
            slots[i] = slot + threads[i];
            _detector.Arrive(threads[i], slots[i]);
        }

        foreach (var thread in threads)
        {
            _detector.Join(thread, slots);
        }
    }
}
