using System.Globalization;

namespace Kassyi.GSharp.Core;

/// <summary>Finds the place of a site of the race detector by its number.</summary>
/// <param name="site">The site number.</param>
/// <param name="place">The registered site.</param>
/// <returns>Whether the site is registered.</returns>
internal delegate bool RaceSiteResolver(int site, out ManagedRaceSite place);

/// <summary>
/// The race detector of the managed path for one block: it reports the accesses of the threads of the block to memory
/// that the launch registered, and throws a <see cref="GpuDataRaceException"/> at the access that two threads make
/// without anything that orders them, when one of the two writes.
/// </summary>
/// <remarks>
/// <para>
/// Time is cut into epochs: the start of a block and every release of a block barrier begin a new one, which orders
/// everything before it, so a record from an earlier epoch is as good as none. Inside an epoch two threads of different
/// warps are never ordered; two lanes of one warp are ordered by a <c>Gpu.SyncWarp</c> that both took part in (and by
/// what such an ordering implies through other lanes), which each thread tracks as a clock and a vector of the clocks it
/// has learned (<see cref="Arrive"/> and <see cref="Join"/>). A shuffle, a vote or a reduction orders nothing (the CUDA
/// guide gives them no memory ordering).
/// </para>
/// <para>
/// What a thread that exited has written: when a thread writes and exits, and the other threads of the block pass a
/// barrier, the barrier starts a new epoch, so a later read by another thread is not reported. Whether the GPU
/// guarantees that such a write is visible after the barrier is undecided (the documentation orders the memory of the
/// threads that arrive at a barrier; an exited thread arrives at none), so this is not a rule of the detector yet. If
/// it is decided that the write must not be ordered, the detector needs a thread exit entry that keeps the records of the
/// exited thread live across the epochs (<see cref="IsRecordLive"/> is the one place that decides whether a record
/// still counts); nothing else changes.
/// </para>
/// <para>
/// The detector does not depend on <see cref="ManagedGpuContext"/>: the callers pass the number of the thread and the
/// site of every access. The state of an element is guarded by a lock bit in its record, and readers of an element that
/// several warps read take no lock, so that threads that run concurrently use the same detector.
/// </para>
/// </remarks>
internal sealed class ManagedRaceDetector
{
    /// <summary>The largest number of threads of a block.</summary>
    internal const int MaxThreads = 1024;

    /// <summary>The number of lanes of a warp.</summary>
    internal const int WarpSize = 32;

    /// <summary>The number of arrival slots: the warp records of the threads (two for each).</summary>
    internal const int ArrivalSlots = 2 * MaxThreads;

    private const int PoolBudgetBytes = 16 * 1024 * 1024;

    private readonly long[] _clockEpoch = new long[MaxThreads];
    private readonly uint[] _clock = new uint[MaxThreads];
    private readonly object _rangeLock = new();
    private readonly object _poolLock = new();
    private readonly object _extLock = new();
    private readonly Stack<RacePage> _pagePool = new();
    private RaceExt?[] _exts = new RaceExt?[16];
    private WarpArrays? _warp;
    private RaceRangeSnapshot _snapshot = RaceRangeSnapshot.Empty;
    private long _epoch = 1;
    private int _extUsed;
    private readonly Stack<int> _extFree = new();
    private int _orderDependent;
    private int _unnamedRegions;

    /// <summary>The finder of the sites that a report names the accesses by.</summary>
    internal RaceSiteResolver SiteResolver { get; set; } = ManagedGpuContext.TryGetRaceSite;

    /// <summary>The number of threads of the block in x, which a report writes the thread number in.</summary>
    internal int BlockDimX { get; set; } = MaxThreads;

    /// <summary>The number of threads of the block in y.</summary>
    internal int BlockDimY { get; set; } = 1;

    /// <summary>The x of the block in the grid.</summary>
    internal int BlockIndexX { get; set; }

    /// <summary>The y of the block in the grid.</summary>
    internal int BlockIndexY { get; set; }

    /// <summary>The z of the block in the grid.</summary>
    internal int BlockIndexZ { get; set; }

    /// <summary>
    /// The epoch the block is in: it grows by one at the start of a block and at every release of a block barrier, and
    /// never goes back across launches.
    /// </summary>
    internal long Epoch => Volatile.Read(ref _epoch);

    /// <summary>
    /// Whether a pair of atomic updates that no ordering separates was met that does not give the same result in every
    /// order (updates of different kinds, one that uses its result, or of different widths), in this launch.
    /// </summary>
    internal bool OrderDependent => Volatile.Read(ref _orderDependent) != 0;

    /// <summary>Whether a launch has begun and not ended.</summary>
    internal bool Active { get; private set; }

    /// <summary>The number of pages of the shadow that the ranges hold.</summary>
    internal int PageCount
    {
        get
        {
            var count = 0;
            foreach (var range in Volatile.Read(ref _snapshot).Ranges)
            {
                foreach (var page in range.Pages)
                {
                    count += page is null ? 0 : 1;
                }
            }

            return count;
        }
    }

    /// <summary>The number of extensions taken in this epoch.</summary>
    internal int ExtensionCount => Volatile.Read(ref _extUsed);

    /// <summary>The bytes of pages and extensions the detector keeps for the next launch.</summary>
    internal long PooledBytes
    {
        get
        {
            long bytes;
            lock (_poolLock)
            {
                bytes = (long)_pagePool.Count * RacePage.Bytes;
            }

            lock (_extLock)
            {
                foreach (var ext in _exts)
                {
                    bytes += ext?.Bytes ?? 0;
                }
            }

            return bytes;
        }
    }

    /// <summary>Starts a launch: the ranges of its arguments are what the detector checks until <see cref="EndLaunch"/>.</summary>
    /// <param name="ranges">The ranges of the arguments; a null or empty range is left out.</param>
    internal void BeginLaunch(ReadOnlySpan<ManagedRaceRange> ranges)
    {
        lock (_rangeLock)
        {
            // A second launch would empty the ranges of the first when it ended, and the first would stop finding races
            if (Active)
            {
                throw new InvalidOperationException(
                    "A launch began while the race detector still holds the ranges of another launch.");
            }

            _unnamedRegions = 0;
            var parts = new List<RaceRangePart>(ranges.Length);
            foreach (var range in ranges)
            {
                parts.Add(new RaceRangePart(range.Start, range.Start + range.Length, range.ElementSize, range.Name,
                    RaceRangeKind.Argument));
            }

            Rebuild(parts, RaceMove.None);
            Volatile.Write(ref _orderDependent, 0);
            Active = true;
        }
    }

    /// <summary>
    /// Ends the launch: the ranges go, their pages go back to the pool (what is over 16 MB is dropped) and so do the
    /// extensions.
    /// </summary>
    internal void EndLaunch()
    {
        lock (_rangeLock)
        {
            Rebuild([], RaceMove.None);
            Active = false;
        }

        lock (_poolLock)
        {
            while ((long)_pagePool.Count * RacePage.Bytes > PoolBudgetBytes)
            {
                _pagePool.Pop();
            }
        }

        lock (_extLock)
        {
            long bytes = 0;
            for (var i = 0; i < _exts.Length; i++)
            {
                bytes += _exts[i]?.Bytes ?? 0;
                if (bytes > PoolBudgetBytes)
                {
                    _exts[i] = null;
                }
            }

            _extUsed = 0;
            _extFree.Clear();
        }
    }

    /// <summary>
    /// Registers a range that the launch makes later: a region of shared memory or a block of the device heap. Where it
    /// overlaps a range that is registered, the two are one range and keep what the detector remembered of their elements;
    /// a block that was freed must be dropped with <see cref="UnregisterRange"/> first, or its records are the new block's.
    /// </summary>
    /// <param name="start">The address of the first byte.</param>
    /// <param name="length">The size in bytes.</param>
    /// <param name="granule">The unit a race is told apart in, in bytes.</param>
    /// <param name="name">The name of the range for a report; a region of shared memory without one is numbered in the order of the block's registrations (<c>#1</c>, <c>#2</c>).</param>
    /// <param name="kind">What the range is.</param>
    internal void RegisterRange(nint start, nint length, int granule, string name, RaceRangeKind kind)
    {
        lock (_rangeLock)
        {
            if (kind == RaceRangeKind.SharedMemory && name.Length == 0)
            {
                name = "#" + Interlocked.Increment(ref _unnamedRegions).ToString(CultureInfo.InvariantCulture);
            }

            var part = new RaceRangePart(start, start + length, granule, name, kind);
            if (!ManagedRaceRangeBuilder.IsValid(part))
            {
                return;
            }

            // Only the ranges that the part overlaps are built again, as one range with it
            var ranges = Volatile.Read(ref _snapshot).Ranges;
            ManagedRaceRangeBuilder.FindOverlap(ranges, part.Start, part.End, out var first, out var last);
            Splice(ranges, first, last, [ManagedRaceRangeBuilder.MergeWith(ranges, first, last, part)]);
        }
    }

    /// <summary>Drops the range that was registered at <paramref name="start"/>, and what is remembered in it.</summary>
    /// <param name="start">The address that the range was registered at.</param>
    internal void UnregisterRange(nint start)
    {
        lock (_rangeLock)
        {
            // The part lies in the one range that holds its first byte; the rest of that range may fall apart without it
            var ranges = Volatile.Read(ref _snapshot).Ranges;
            var at = ManagedRaceRangeBuilder.FirstEndingAfter(ranges, start);
            if (at >= ranges.Length || ranges[at].Start > start)
            {
                return;
            }

            var index = ManagedRaceRangeBuilder.IndexOfPart(ranges[at], start);
            if (index >= 0)
            {
                Splice(ranges, at, at + 1, ManagedRaceRangeBuilder.WithoutPart(ranges[at], index));
            }
        }
    }

    /// <summary>
    /// Moves a range to a new place that holds a copy of it (a region of shared memory that grew): what the detector
    /// remembered of the elements goes with it.
    /// </summary>
    /// <param name="oldStart">The address that the range was registered at.</param>
    /// <param name="newStart">The address of the copy.</param>
    /// <param name="newLength">The size of the copy in bytes.</param>
    internal void ReplaceRange(nint oldStart, nint newStart, nint newLength)
    {
        lock (_rangeLock)
        {
            var parts = new List<RaceRangePart>();
            foreach (var range in Volatile.Read(ref _snapshot).Ranges)
            {
                parts.AddRange(range.Parts);
            }

            var index = parts.FindIndex(part => part.Start == oldStart);
            if (index < 0)
            {
                return;
            }

            var old = parts[index];
            parts[index] = old with { Start = newStart, End = newStart + newLength };
            Rebuild(parts, new RaceMove(old.Start, old.End, newStart));
        }
    }

    /// <summary>Starts the epoch of a block: nothing remembered orders anything of it.</summary>
    internal void BeginBlock()
    {
        // The regions of shared memory that a block declares without a name are numbered from 1 in each block
        Volatile.Write(ref _unnamedRegions, 0);
        AdvanceEpoch();
    }

    /// <summary>The block barrier released the threads that waited at it: a new epoch begins.</summary>
    internal void Barrier() => AdvanceEpoch();

    /// <summary>Sets the epoch, for the tests that reach the wrap of its low 24 bits.</summary>
    /// <param name="epoch">The new epoch, at least 1.</param>
    internal void ForceEpoch(long epoch)
    {
        Volatile.Write(ref _epoch, epoch);
        lock (_extLock)
        {
            _extUsed = 0;
            _extFree.Clear();
        }
    }

    /// <summary>Reports a plain read of <paramref name="size"/> bytes.</summary>
    internal void Read(int tid, nint address, int size, int site) =>
        Access(tid, address, size, RaceOp.Read, ManagedRaceAtomicFamily.Add, 0, 0, false, site);

    /// <summary>Reports a plain write of <paramref name="size"/> bytes.</summary>
    internal void Write(int tid, nint address, int size, int site) =>
        Access(tid, address, size, RaceOp.Write, ManagedRaceAtomicFamily.Add, 0, 0, false, site);

    /// <summary>Reports an atomic operation on <paramref name="size"/> bytes.</summary>
    /// <param name="tid">The thread.</param>
    /// <param name="address">The address.</param>
    /// <param name="size">The size of the operand in bytes.</param>
    /// <param name="family">The kind of the operation; <see cref="ManagedRaceAtomicFamily.Load"/> is an atomic read.</param>
    /// <param name="operand">The operand as the entry <see cref="ManagedGpuContext.__gsharp_race_atomic"/> takes it.</param>
    /// <param name="operand2">The second operand of a compare-and-swap.</param>
    /// <param name="usesResult">Whether the code uses the value that the operation returns.</param>
    /// <param name="site">The site of the operation.</param>
    internal void Atomic(int tid, nint address, int size, ManagedRaceAtomicFamily family, ulong operand, ulong operand2,
        bool usesResult, int site) =>
        Access(tid, address, size, family == ManagedRaceAtomicFamily.Load ? RaceOp.Load : RaceOp.Atomic, family, operand,
            operand2, usesResult, site);

    /// <summary>
    /// A thread reached a <c>Gpu.SyncWarp</c> in the arrival slot <paramref name="slot"/> of the block: it keeps what it
    /// knows of the other lanes for the lanes that return from the same call.
    /// </summary>
    /// <param name="tid">The thread.</param>
    /// <param name="slot">The slot of the warp record of the call (below <see cref="ArrivalSlots"/>).</param>
    internal void Arrive(int tid, int slot)
    {
        EnsureClock(tid);
        var warp = GetWarpArrays();
        Array.Copy(warp.Vectors, tid * WarpSize, warp.Arrival, slot * WarpSize, WarpSize);
        warp.Arrival[(slot * WarpSize) + (tid & 31)] = _clock[tid];
        warp.ArrivalEpoch[slot] = Epoch;
    }

    /// <summary>
    /// A thread returned from a <c>Gpu.SyncWarp</c>: it learns what every lane that took part knew when it arrived.
    /// </summary>
    /// <param name="tid">The thread.</param>
    /// <param name="slots">The arrival slots of the lanes of the call, the thread's own included.</param>
    internal void Join(int tid, ReadOnlySpan<int> slots)
    {
        EnsureClock(tid);
        var warp = GetWarpArrays();
        var epoch = Epoch;
        var row = warp.Vectors.AsSpan(tid * WarpSize, WarpSize);
        foreach (var slot in slots)
        {
            // An arrival of an earlier epoch is no arrival of this one
            if (warp.ArrivalEpoch[slot] != epoch)
            {
                continue;
            }

            var arrival = warp.Arrival.AsSpan(slot * WarpSize, WarpSize);
            for (var lane = 0; lane < WarpSize; lane++)
            {
                row[lane] = Math.Max(row[lane], arrival[lane]);
            }
        }

        // What the thread does from here on is after everything the others learned about it
        _clock[tid] = checked(_clock[tid] + 1);
    }

    /// <summary>Allocates the arrays of the clocks that <c>Gpu.SyncWarp</c> needs, if they are not there yet.</summary>
    internal void EnsureWarpArrays() => GetWarpArrays();

    /// <summary>
    /// Whether the record of the access of the lane <paramref name="lane"/> of the warp of thread <paramref name="tid"/>
    /// with clock <paramref name="clock"/> is ordered before what thread <paramref name="tid"/> does now: it is the
    /// thread's own, or the thread learned that clock of the lane through a <c>Gpu.SyncWarp</c>.
    /// </summary>
    internal bool IsOrdered(int tid, int lane, uint clock)
    {
        if (lane == (tid & 31))
        {
            return true;
        }

        var warp = Volatile.Read(ref _warp);
        return warp is not null && clock <= warp.Vectors[(tid * WarpSize) + lane];
    }

    /// <summary>Notes that a pair of atomic updates that no ordering separates may give another result in another order.</summary>
    internal void MarkOrderDependent() => Volatile.Write(ref _orderDependent, 1);

    /// <summary>Finds the place of a site, when it is registered.</summary>
    internal bool TryResolveSite(int site, out ManagedRaceSite place) => SiteResolver(site, out place);

    /// <summary>Throws the exception that reports the race of the access of <paramref name="actor"/> with an earlier one.</summary>
    internal void ThrowRace(in RaceActor actor, RaceWitnessKind witness, int witnessFamily, int witnessTid, int witnessSite,
        in RaceLocation location) =>
        throw new GpuDataRaceException(
            ManagedRaceMessage.Build(this, actor, witness, witnessFamily, witnessTid, witnessSite, location))
        {
            AttributedThread = Math.Min(actor.Tid, witnessTid)
        };

    /// <summary>
    /// Whether a record that was made in the epoch in the low 24 bits of <paramref name="recordEpoch"/> still orders
    /// anything: only a record of the current epoch counts.
    /// </summary>
    /// <remarks>
    /// The one place that decides it. The records of a thread that exited could stay live here if the GPU does not make
    /// the writes of an exited thread visible after a barrier (undecided, see the remarks of the type).
    /// </remarks>
    private static bool IsRecordLive(int recordEpoch, int currentEpoch) => recordEpoch == currentEpoch;

    private static AtomicKey MakeKey(ManagedRaceAtomicFamily family, ulong operand, ulong operand2, int width) =>
        family is ManagedRaceAtomicFamily.Add or ManagedRaceAtomicFamily.And or ManagedRaceAtomicFamily.Or
            or ManagedRaceAtomicFamily.Xor or ManagedRaceAtomicFamily.Min or ManagedRaceAtomicFamily.Max
            or ManagedRaceAtomicFamily.MinUnsigned or ManagedRaceAtomicFamily.MaxUnsigned
            ? new AtomicKey((int)family, 0, 0, width)
            : new AtomicKey((int)family, operand, operand2, width);

    private void Access(int tid, nint address, int size, RaceOp op, ManagedRaceAtomicFamily family, ulong operand,
        ulong operand2, bool usesResult, int site)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        var end = address + size;
        if (size <= 0 || end <= snapshot.Min || address >= snapshot.Max)
        {
            return;
        }

        var range = snapshot.FindFrom(address);
        if (range is null || range.Start >= end)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)tid, (uint)MaxThreads);
        EnsureClock(tid);
        var actor = new RaceActor(this, tid, _clock[tid], site, op, op == RaceOp.Atomic ? (int)family : -1);
        var key = op == RaceOp.Atomic ? MakeKey(family, operand, operand2, size) : default;

        // An access is checked element by element, in every range that it touches; the bytes that no range holds are not
        while (true)
        {
            var granule = range.Granule;
            var first = (long)(Math.Max(address, range.Start) - range.Start);
            var last = (long)(Math.Min(end, range.End) - range.Start);
            for (var element = first / granule; element * granule < last; element++)
            {
                var elementStart = element * granule;
                var from = (int)(Math.Max(first, elementStart) - elementStart);
                var to = (int)(Math.Min(last, elementStart + granule) - elementStart);
                AccessElement(range, element, from, to - from, actor, key, usesResult);
            }

            if (end <= range.End)
            {
                return;
            }

            range = snapshot.FindFrom(range.End);
            if (range is null || range.Start >= end)
            {
                return;
            }
        }
    }

    private void AccessElement(RaceRange range, long element, int offset, int length, in RaceActor actor,
        in AtomicKey key, bool usesResult)
    {
        var page = GetPage(range, (int)(element / RacePage.Elements));
        var index = (int)(element % RacePage.Elements);
        ref var entry = ref page.Entries[index];
        var whole = offset == 0 && length == range.Granule;
        var epoch = (int)(Epoch & RaceEntry.EpochMask);
        if (actor.Op == RaceOp.Read && whole && TryFastRead(ref entry, epoch, actor))
        {
            return;
        }

        var word = LockEntry(ref entry.Word);
        var version = (((word >> 24) & 0x7F) + 1) & 0x7F;
        var next = epoch | (version << 24);
        try
        {
            if (!IsRecordLive(word & RaceEntry.EpochMask, epoch))
            {
                // A record of an earlier epoch is no record
                entry.WriteTid = RaceEntry.None;
                entry.ReadTid = RaceEntry.None;
                entry.WriteClock = 0;
                entry.ReadClock = 0;
            }

            var location = new RaceLocation(range, element, range.Start + (nint)(element * range.Granule));
            if (whole && actor.Op is RaceOp.Read or RaceOp.Write && entry.ReadTid != RaceEntry.Extended
                && TrySimple(ref entry, page, index, range.Granule, actor, location))
            {
                return;
            }

            var extIndex = ExtensionOf(ref entry, page, index, range.Granule, out var ext);
            ManagedRaceRules.Apply(actor, ext, offset, length, key, usesResult, location);
            Normalize(ref entry, page, index, ext, extIndex, range.Granule);
            if (entry.ReadTid is not (RaceEntry.ReadMulti or RaceEntry.Extended))
            {
                ReleaseExt(extIndex);
            }
        }
        finally
        {
            // The lock goes also when the access throws: the record is as it was, or empty for the new epoch
            Volatile.Write(ref entry.Word, next);
        }
    }

    // A read of an element that reads of several warps already share, or that this very thread read at the same clock:
    // the access changes nothing and needs no lock. A writer in between changes the word, which a reader notices
    private bool TryFastRead(ref RaceEntry entry, int epoch, in RaceActor actor)
    {
        var before = Volatile.Read(ref entry.Word);
        if ((before & RaceEntry.LockBit) != 0 || (before & RaceEntry.EpochMask) != epoch)
        {
            return false;
        }

        var writeTid = entry.WriteTid;
        var writeClock = entry.WriteClock;
        var readTid = entry.ReadTid;
        var readClock = entry.ReadClock;
        var ordered = writeTid == RaceEntry.None
            || ((writeTid >> 5) == actor.Warp && IsOrdered(actor.Tid, writeTid & 31, writeClock));
        var shared = readTid == RaceEntry.ReadMulti || (readTid == actor.Tid && readClock == actor.Clock);
        Thread.MemoryBarrier();
        return ordered && shared && Volatile.Read(ref entry.Word) == before;
    }

    // The accesses that keep an element in the record itself: a whole-element read or write with at most one reader or
    // one warp of readers. Returns false, with the record unchanged, when the element needs its extension
    private bool TrySimple(ref RaceEntry entry, RacePage page, int index, int granule, in RaceActor actor,
        in RaceLocation location)
    {
        if (entry.WriteTid != RaceEntry.None && !IsOrdered(actor, entry.WriteTid, entry.WriteClock))
        {
            ThrowRace(actor, RaceWitnessKind.Write, -1, entry.WriteTid, page.WriteSite[index], location);
        }

        if (actor.Op == RaceOp.Write)
        {
            if (entry.ReadTid == RaceEntry.ReadMulti)
            {
                var ext = ExtAt((int)entry.ReadClock);
                ManagedRaceRules.FindWitness(actor, ext, ext.Bodies[0].Read, out var tid, out var site);
                ThrowRace(actor, RaceWitnessKind.Read, -1, tid, site, location);
            }

            if (entry.ReadTid != RaceEntry.None && !IsOrdered(actor, entry.ReadTid, entry.ReadClock))
            {
                ThrowRace(actor, RaceWitnessKind.Read, -1, entry.ReadTid, page.ReadSite[index], location);
            }

            entry.WriteTid = (ushort)actor.Tid;
            entry.WriteClock = actor.Clock;
            page.WriteSite[index] = actor.Site;
            entry.ReadTid = RaceEntry.None;
            entry.ReadClock = 0;
            return true;
        }

        if (entry.ReadTid == RaceEntry.ReadMulti)
        {
            return true;
        }

        if (entry.ReadTid == RaceEntry.None || IsOrdered(actor, entry.ReadTid, entry.ReadClock))
        {
            entry.ReadTid = (ushort)actor.Tid;
            entry.ReadClock = actor.Clock;
            page.ReadSite[index] = actor.Site;
            return true;
        }

        if ((entry.ReadTid >> 5) == actor.Warp)
        {
            // Two lanes of one warp, not ordered: a set of lanes, which lives in the extension
            return false;
        }

        // A read of another warp: no later access of the epoch is ordered after both. The two witnesses are in the
        // extension, the record keeps the last write for the readers that take no lock
        var extIndex = AcquireExt(out var shared);
        shared.AddBody(0, granule);
        ref var body = ref shared.Bodies[0];
        body.Write = entry.WriteTid == RaceEntry.None
            ? default
            : RaceSet.OfSingle(entry.WriteTid >> 5, entry.WriteTid & 31, entry.WriteClock, page.WriteSite[index]);
        body.Read = new RaceSet
        {
            Form = RaceSetForm.Multi,
            Warp = (byte)(entry.ReadTid >> 5),
            Lane = (byte)(entry.ReadTid & 31),
            Site = page.ReadSite[index],
            Warp2 = (byte)actor.Warp,
            Lane2 = (byte)actor.Lane,
            Site2 = actor.Site
        };
        entry.ReadTid = RaceEntry.ReadMulti;
        entry.ReadClock = (uint)extIndex;
        return true;
    }

    private bool IsOrdered(in RaceActor actor, ushort recordTid, uint recordClock) =>
        (recordTid >> 5) == actor.Warp && IsOrdered(actor.Tid, recordTid & 31, recordClock);

    // The extension of the element, built from the record when it has none yet
    private int ExtensionOf(ref RaceEntry entry, RacePage page, int index, int granule, out RaceExt ext)
    {
        if (entry.ReadTid is RaceEntry.ReadMulti or RaceEntry.Extended)
        {
            var existing = (int)entry.ReadClock;
            ext = ExtAt(existing);
            return existing;
        }

        var created = AcquireExt(out ext);
        ext.AddBody(0, granule);
        ref var body = ref ext.Bodies[0];
        if (entry.WriteTid != RaceEntry.None)
        {
            body.Write = RaceSet.OfSingle(entry.WriteTid >> 5, entry.WriteTid & 31, entry.WriteClock, page.WriteSite[index]);
        }

        if (entry.ReadTid != RaceEntry.None)
        {
            body.Read = RaceSet.OfSingle(entry.ReadTid >> 5, entry.ReadTid & 31, entry.ReadClock, page.ReadSite[index]);
        }

        return created;
    }

    // Writes the extension back into the record when the element is simple again, or points the record at it
    private static void Normalize(ref RaceEntry entry, RacePage page, int index, RaceExt ext, int extIndex, int granule)
    {
        if (ext.Count == 1 && ext.Bodies[0].Is(0, granule))
        {
            ref var body = ref ext.Bodies[0];
            var plain = body.Load.IsEmpty && body.Atomic.IsEmpty && body.Write.Form is RaceSetForm.Empty or RaceSetForm.Single;
            if (plain && body.Read.Form is RaceSetForm.Empty or RaceSetForm.Single or RaceSetForm.Multi)
            {
                if (body.Write.IsEmpty)
                {
                    entry.WriteTid = RaceEntry.None;
                    entry.WriteClock = 0;
                }
                else
                {
                    entry.WriteTid = (ushort)((body.Write.Warp << 5) | body.Write.Lane);
                    entry.WriteClock = body.Write.Clock;
                    page.WriteSite[index] = body.Write.Site;
                }

                switch (body.Read.Form)
                {
                    case RaceSetForm.Empty:
                        entry.ReadTid = RaceEntry.None;
                        entry.ReadClock = 0;
                        break;
                    case RaceSetForm.Single:
                        entry.ReadTid = (ushort)((body.Read.Warp << 5) | body.Read.Lane);
                        entry.ReadClock = body.Read.Clock;
                        page.ReadSite[index] = body.Read.Site;
                        break;
                    default:
                        entry.ReadTid = RaceEntry.ReadMulti;
                        entry.ReadClock = (uint)extIndex;
                        break;
                }

                return;
            }
        }

        entry.WriteTid = RaceEntry.None;
        entry.WriteClock = 0;
        entry.ReadTid = RaceEntry.Extended;
        entry.ReadClock = (uint)extIndex;
    }

    private static int LockEntry(ref int word)
    {
        var spin = new SpinWait();
        while (true)
        {
            var current = Volatile.Read(ref word);
            if ((current & RaceEntry.LockBit) == 0
                && Interlocked.CompareExchange(ref word, current | RaceEntry.LockBit, current) == current)
            {
                return current;
            }

            spin.SpinOnce();
        }
    }

    private RacePage GetPage(RaceRange range, int pageIndex)
    {
        var page = Volatile.Read(ref range.Pages[pageIndex]);
        if (page is not null)
        {
            return page;
        }

        var fresh = TakePage();
        var prior = Interlocked.CompareExchange(ref range.Pages[pageIndex], fresh, null);
        if (prior is null)
        {
            return fresh;
        }

        ReturnPage(fresh);
        return prior;
    }

    // A page from the pool holds the records of the range it served before, so it is cleared when it is taken
    private RacePage TakePage()
    {
        lock (_poolLock)
        {
            if (_pagePool.TryPop(out var pooled))
            {
                pooled.Clear();
                return pooled;
            }
        }

        return new RacePage();
    }

    private void ReturnPage(RacePage page)
    {
        lock (_poolLock)
        {
            _pagePool.Push(page);
        }
    }

    private int AcquireExt(out RaceExt ext)
    {
        lock (_extLock)
        {
            // A slot that a record gave back is taken first: the extensions that are live at once bound the table, not the
            // number of times an element needed one
            var index = _extFree.TryPop(out var freed) ? freed : _extUsed++;
            if (index >= _exts.Length)
            {
                Array.Resize(ref _exts, Math.Max(_exts.Length * 2, index + 1));
            }

            ext = _exts[index] ??= new RaceExt();
            ext.Reset();
            return index;
        }
    }

    // The record of the element no longer names the extension (Normalize wrote it back into the record), so the slot is
    // free for the next element that needs one. Only the thread that holds the lock of the element comes here, and no other
    // reader looks at an extension without that lock
    private void ReleaseExt(int index)
    {
        lock (_extLock)
        {
            _extFree.Push(index);
        }
    }

    // Empties the extension table while the records still name its slots, so that the next access to such a record fails as
    // the detector would fail on a table it could not grow: the tests use it to make a range replacement throw half way
    internal void DropExtensions()
    {
        lock (_extLock)
        {
            Array.Clear(_exts);
        }
    }

    private RaceExt ExtAt(int index)
    {
        lock (_extLock)
        {
            return _exts[index] ?? throw new InvalidOperationException("The race record names an extension that is not there.");
        }
    }

    private void AdvanceEpoch()
    {
        var next = Epoch + 1;
        if ((next & RaceEntry.EpochMask) == 0)
        {
            // The epoch of a record has 24 bits: when it comes round again, a record of the epoch 2^24 ago would look live
            foreach (var range in Volatile.Read(ref _snapshot).Ranges)
            {
                foreach (var page in range.Pages)
                {
                    page?.Clear();
                }
            }

            next++;
        }

        lock (_extLock)
        {
            // Every extension of the epoch before is free: no live record names one
            _extUsed = 0;
            _extFree.Clear();
        }

        Volatile.Write(ref _epoch, next);
    }

    // Starts the clock of a thread the first time it acts in an epoch
    private void EnsureClock(int tid)
    {
        var epoch = Epoch;
        if (_clockEpoch[tid] == epoch)
        {
            return;
        }

        _clock[tid] = 1;
        var warp = Volatile.Read(ref _warp);
        if (warp is not null)
        {
            Array.Clear(warp.Vectors, tid * WarpSize, WarpSize);
        }

        _clockEpoch[tid] = epoch;
    }

    private WarpArrays GetWarpArrays()
    {
        var warp = Volatile.Read(ref _warp);
        if (warp is not null)
        {
            return warp;
        }

        lock (_rangeLock)
        {
            // A thread that has a clock in this epoch has none of the vectors yet, which is the same as zeros
            return _warp ??= new WarpArrays();
        }
    }

    // Replaces the table of ranges by the one that the registered parts make. A range that did not change keeps its pages;
    // of a range that changed (one that another range was merged with, one that grew or went) the records go to the
    // elements that hold the same bytes in the new ranges. Called with the range lock held
    private void Rebuild(List<RaceRangePart> parts, in RaceMove move)
    {
        var old = Volatile.Read(ref _snapshot).Ranges;
        var built = ManagedRaceRangeBuilder.Build(parts);
        var kept = new bool[old.Length];
        var changed = new bool[built.Length];
        for (var i = 0; i < built.Length; i++)
        {
            var matched = false;
            for (var j = 0; j < old.Length && !matched; j++)
            {
                if (!kept[j] && old[j].SameAs(built[i]))
                {
                    // Not changed: it keeps its shadow
                    built[i] = old[j];
                    kept[j] = matched = true;
                }
            }

            changed[i] = !matched;
        }

        // Carrying the records takes pages and can fail (an allocation): nothing goes back to the pool until the new table is
        // the one that is published, so that a failure leaves the old table the only owner of its pages
        for (var j = 0; j < old.Length; j++)
        {
            if (!kept[j])
            {
                CarryRecordsOf(old[j], built, changed, move);
            }
        }

        Volatile.Write(ref _snapshot, new RaceRangeSnapshot(built));
        for (var j = 0; j < old.Length; j++)
        {
            if (!kept[j])
            {
                ReleasePages(old[j]);
            }
        }
    }

    // Replaces the ranges [first, last) of the table by the ranges that the registered parts of them make now (the ranges
    // that a part joined, or the pieces of one that lost a part); the other ranges are the same objects, so they keep their
    // pages. Called with the range lock held
    private void Splice(RaceRange[] ranges, int first, int last, RaceRange[] replacement)
    {
        var built = new RaceRange[ranges.Length - (last - first) + replacement.Length];
        Array.Copy(ranges, 0, built, 0, first);
        Array.Copy(replacement, 0, built, first, replacement.Length);
        Array.Copy(ranges, last, built, first + replacement.Length, ranges.Length - last);
        for (var j = first; j < last; j++)
        {
            CarryRecordsOf(ranges[j], replacement, null, RaceMove.None);
        }

        Volatile.Write(ref _snapshot, new RaceRangeSnapshot(built));
        for (var j = first; j < last; j++)
        {
            ReleasePages(ranges[j]);
        }
    }

    // Hands the records of a range that is replaced to the new ranges that hold its bytes (those marked changed, all of
    // them when none are marked). The pages of the range stay where they are: they go back only after the new table is
    // published (ReleasePages), so a failure here leaves the old table the only owner of its pages
    private void CarryRecordsOf(RaceRange old, RaceRange[] targets, bool[]? changed, in RaceMove move)
    {
        for (var i = 0; i < targets.Length; i++)
        {
            if (changed is null || changed[i])
            {
                CarryRecords(old, targets[i], move);
            }
        }
    }

    // Gives the pages of a range that the published table no longer holds back to the pool, once each. The pages go back at
    // once: this assumes that only one thread of the launch runs at a time, so that no other thread is inside an access of
    // the range that is replaced and still holds one of its pages
    private void ReleasePages(RaceRange old)
    {
        foreach (var page in old.Pages)
        {
            if (page is not null)
            {
                ReturnPage(page);
            }
        }
    }

    // Copies the records of the elements of one range to the elements of another that hold the same bytes (the bytes of the
    // moved part at their new place). An old element is split into the new elements it covers when the new unit divides
    // the old one (a finer region was merged in); when it does not (a finer region was removed, so the unit grew), or when
    // an element straddles the edge of the other range, the record is dropped, which can only miss a race. Where two
    // records meet at one element, the one that is there stays
    private void CarryRecords(RaceRange from, RaceRange to, in RaceMove move)
    {
        if (from.Granule % to.Granule != 0)
        {
            return;
        }

        var granule = from.Granule;
        for (var pageIndex = 0; pageIndex < from.Pages.Length; pageIndex++)
        {
            var source = from.Pages[pageIndex];
            if (source is null)
            {
                continue;
            }

            for (var i = 0; i < RacePage.Elements; i++)
            {
                if (source.Entries[i].Word == 0)
                {
                    continue;
                }

                var address = from.Start + (nint)(((long)pageIndex * RacePage.Elements + i) * granule);

                // The record goes with the bytes to their new place; the bytes that stay where they were keep it too
                CopyRecord(to, move.Map(address), granule, source, i);
                if (move.Contains(address) && move.Map(address) != address)
                {
                    CopyRecord(to, address, granule, source, i);
                }
            }
        }
    }

    // Puts the record of the old element (granule bytes) into the elements of the range that hold its bytes from target on
    private void CopyRecord(RaceRange to, nint target, int granule, RacePage source, int i)
    {
        for (var part = 0; part < granule; part += to.Granule)
        {
            var place = target + part;
            var offset = (long)(place - to.Start);
            if (place < to.Start || place + to.Granule > to.End || offset % to.Granule != 0)
            {
                continue;
            }

            var element = offset / to.Granule;
            var page = GetPage(to, (int)(element / RacePage.Elements));
            var index = (int)(element % RacePage.Elements);
            if (page.Entries[index].Word != 0)
            {
                continue;
            }

            var entry = source.Entries[i];
            entry.Word &= ~RaceEntry.LockBit;
            if (entry.ReadTid is RaceEntry.ReadMulti or RaceEntry.Extended)
            {
                // The record names an extension: the copy gets an extension of its own, with the bodies that lie in its bytes
                var original = ExtAt((int)entry.ReadClock);
                if (!original.HasBodyIn(part, to.Granule))
                {
                    continue;
                }

                var extIndex = AcquireExt(out var copy);
                copy.CopyFrom(original, part, to.Granule);
                Normalize(ref entry, page, index, copy, extIndex, to.Granule);
            }
            else
            {
                page.WriteSite[index] = source.WriteSite[i];
                page.ReadSite[index] = source.ReadSite[i];
            }

            page.Entries[index] = entry;
        }
    }

    private sealed class WarpArrays
    {
        public readonly uint[] Vectors = new uint[MaxThreads * WarpSize];
        public readonly uint[] Arrival = new uint[ArrivalSlots * WarpSize];
        public readonly long[] ArrivalEpoch = new long[ArrivalSlots];
    }
}
