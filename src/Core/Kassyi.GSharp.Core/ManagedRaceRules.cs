namespace Kassyi.GSharp.Core;

/// <summary>What an access does to an element.</summary>
internal enum RaceOp
{
    /// <summary>A plain read.</summary>
    Read,

    /// <summary>A plain write.</summary>
    Write,

    /// <summary>An atomic read (<c>Interlocked.Read</c>): it changes nothing, and its result is used.</summary>
    Load,

    /// <summary>An atomic update of the element.</summary>
    Atomic
}

/// <summary>Which set of an element the other access of a race was found in.</summary>
internal enum RaceWitnessKind
{
    /// <summary>A plain write.</summary>
    Write,

    /// <summary>A plain read.</summary>
    Read,

    /// <summary>An atomic read.</summary>
    AtomicRead,

    /// <summary>An atomic update.</summary>
    AtomicUpdate
}

/// <summary>The element that an access is to, for the text of a report.</summary>
/// <param name="Range">The range that holds the element.</param>
/// <param name="Element">The index of the element in the range.</param>
/// <param name="Address">The address of the first byte of the element.</param>
internal readonly record struct RaceLocation(RaceRange Range, long Element, nint Address);

/// <summary>The thread that makes an access and what the access is.</summary>
internal readonly struct RaceActor(ManagedRaceDetector detector, int tid, uint clock, int site, RaceOp op, int family)
{
    /// <summary>The detector, which holds the clocks.</summary>
    public readonly ManagedRaceDetector Detector = detector;

    /// <summary>The number of the thread in its block.</summary>
    public readonly int Tid = tid;

    /// <summary>The warp of the thread.</summary>
    public readonly int Warp = tid >> 5;

    /// <summary>The lane of the thread.</summary>
    public readonly int Lane = tid & 31;

    /// <summary>The clock of the thread at the access.</summary>
    public readonly uint Clock = clock;

    /// <summary>The site of the access.</summary>
    public readonly int Site = site;

    /// <summary>What the access does.</summary>
    public readonly RaceOp Op = op;

    /// <summary>The <see cref="ManagedRaceAtomicFamily"/> of an atomic update, as an integer.</summary>
    public readonly int Family = family;
}

/// <summary>
/// The rules that decide whether an access to an element races with the accesses the element remembers, and what the
/// element remembers afterwards (<see cref="ManagedRaceDetector"/>).
/// </summary>
/// <remarks>
/// A remembered access is ordered before the access of a thread when it is the thread's own, or when it is of a lane of
/// the same warp and the thread has learned its clock through a <c>Gpu.SyncWarp</c>. Everything remembered belongs to
/// the current epoch: the barriers of the block start a new one, which orders everything before it.
/// </remarks>
internal static class ManagedRaceRules
{
    /// <summary>Whether every access of <paramref name="set"/> is ordered before the access of <paramref name="actor"/>.</summary>
    public static bool IsBefore(in RaceActor actor, RaceExt? ext, in RaceSet set)
    {
        switch (set.Form)
        {
            case RaceSetForm.Empty:
                return true;
            case RaceSetForm.Single:
                return set.Warp == actor.Warp && actor.Detector.IsOrdered(actor.Tid, set.Lane, set.Clock);
            case RaceSetForm.LaneSet:
                return set.Warp == actor.Warp && AllLanesOrdered(actor, ext, set.SetIndex);
            default:
                return false;
        }
    }

    /// <summary>
    /// Finds an access of <paramref name="set"/> that is not ordered before the access of <paramref name="actor"/>: of a
    /// multi set one of the other warp, which no ordering can reach.
    /// </summary>
    public static void FindWitness(in RaceActor actor, RaceExt? ext, in RaceSet set, out int tid, out int site)
    {
        switch (set.Form)
        {
            case RaceSetForm.LaneSet:
                var mask = ext?.SetMask[set.SetIndex] ?? 0;
                var sameWarp = set.Warp == actor.Warp;
                for (var lane = 0; lane < 32; lane++)
                {
                    // The clocks of the actor's warp say nothing about the lanes of another one
                    if ((mask & (1u << lane)) != 0 && ext is not null
                        && !(sameWarp && actor.Detector.IsOrdered(actor.Tid, lane, ext.SetClock[(set.SetIndex * 32) + lane])))
                    {
                        tid = (set.Warp << 5) | lane;
                        site = ext.SetSite[(set.SetIndex * 32) + lane];
                        return;
                    }
                }

                tid = set.Warp << 5;
                site = 0;
                return;
            case RaceSetForm.Multi when set.Warp == actor.Warp:
                tid = (set.Warp2 << 5) | set.Lane2;
                site = set.Site2;
                return;
            default:
                tid = (set.Warp << 5) | set.Lane;
                site = set.Site;
                return;
        }
    }

    /// <summary>Applies the access of <paramref name="actor"/> to the bodies of <paramref name="ext"/>.</summary>
    /// <param name="actor">The thread and what it does.</param>
    /// <param name="ext">The extension of the element.</param>
    /// <param name="offset">The first byte of the access in the element.</param>
    /// <param name="length">The number of bytes of the access in the element.</param>
    /// <param name="key">The key of an atomic update.</param>
    /// <param name="usesResult">Whether the code uses the result of an atomic update.</param>
    /// <param name="location">The element, for a report.</param>
    public static void Apply(in RaceActor actor, RaceExt ext, int offset, int length, in AtomicKey key, bool usesResult,
        in RaceLocation location)
    {
        // The checks go through every body that shares a byte with the access: the same byte is the same memory, whatever
        // range of bytes an earlier access named it by
        var own = -1;
        for (var i = 0; i < ext.Count; i++)
        {
            ref var body = ref ext.Bodies[i];
            if (!body.Overlaps(offset, length))
            {
                continue;
            }

            var same = body.Is(offset, length);
            own = same ? i : own;

            // The report names the first byte that both accesses touch, not the start of the element
            var shared = location with { Address = location.Address + Math.Max(offset, body.Offset) };
            Check(actor, ext, ref body, same, key, usesResult, shared);
        }

        // The update goes to the body of the very same bytes only, never copied to the others
        if (own < 0)
        {
            own = ext.AddBody(offset, length);
        }

        Update(actor, ext, ref ext.Bodies[own], key, usesResult);
    }

    private static void Check(in RaceActor actor, RaceExt ext, ref RaceBody body, bool same, in AtomicKey key,
        bool usesResult, in RaceLocation location)
    {
        switch (actor.Op)
        {
            case RaceOp.Read:
                Conflict(actor, ext, body.Write, RaceWitnessKind.Write, in body, location);
                Conflict(actor, ext, body.Atomic, RaceWitnessKind.AtomicUpdate, in body, location);
                break;
            case RaceOp.Load:
                Conflict(actor, ext, body.Write, RaceWitnessKind.Write, in body, location);
                if (!IsBefore(actor, ext, body.Atomic))
                {
                    actor.Detector.MarkOrderDependent();
                }

                break;
            case RaceOp.Write:
                Conflict(actor, ext, body.Write, RaceWitnessKind.Write, in body, location);
                Conflict(actor, ext, body.Read, RaceWitnessKind.Read, in body, location);
                Conflict(actor, ext, body.Load, RaceWitnessKind.AtomicRead, in body, location);
                Conflict(actor, ext, body.Atomic, RaceWitnessKind.AtomicUpdate, in body, location);
                break;
            default:
                Conflict(actor, ext, body.Write, RaceWitnessKind.Write, in body, location);
                Conflict(actor, ext, body.Read, RaceWitnessKind.Read, in body, location);
                if (!IsBefore(actor, ext, body.Load))
                {
                    actor.Detector.MarkOrderDependent();
                }

                // Atomic updates that no ordering separates are not a race, but they give the same result in every order
                // only when they commute and none of them used its result
                if (!IsBefore(actor, ext, body.Atomic)
                    && (!same || usesResult || body.AnyUsesResult || body.KeyMixed || body.Key != key))
                {
                    actor.Detector.MarkOrderDependent();
                }

                break;
        }
    }

    private static void Conflict(in RaceActor actor, RaceExt ext, in RaceSet set, RaceWitnessKind kind, in RaceBody body,
        in RaceLocation location)
    {
        if (IsBefore(actor, ext, set))
        {
            return;
        }

        FindWitness(actor, ext, set, out var tid, out var site);
        var family = kind == RaceWitnessKind.AtomicUpdate && !body.KeyMixed ? body.Key.Family : -1;
        actor.Detector.ThrowRace(actor, kind, family, tid, site, location);
    }

    private static void Update(in RaceActor actor, RaceExt ext, ref RaceBody body, in AtomicKey key, bool usesResult)
    {
        switch (actor.Op)
        {
            case RaceOp.Read:
                Add(ref body.Read, actor, ext, mayReplace: true);
                break;
            case RaceOp.Load:
                Add(ref body.Load, actor, ext, mayReplace: true);
                break;
            case RaceOp.Write:
                // A write that passed the checks is ordered after everything the body remembers
                Release(ref body.Read, ext);
                Release(ref body.Load, ext);
                Release(ref body.Atomic, ext);
                Release(ref body.Write, ext);
                body.Write = RaceSet.OfSingle(actor.Warp, actor.Lane, actor.Clock, actor.Site);
                body.Key = default;
                body.KeyMixed = false;
                body.AnyUsesResult = false;
                break;
            default:
                // An earlier update can be dropped for the new one only when they are the same kind and none used its
                // result: otherwise a later access that the new one orders does not order the earlier one's pair
                var empty = body.Atomic.IsEmpty;
                var mayReplace = empty || (body.Key == key && !body.KeyMixed && !body.AnyUsesResult);
                if (empty)
                {
                    body.Key = key;
                }
                else if (body.Key != key)
                {
                    body.KeyMixed = true;
                }

                Add(ref body.Atomic, actor, ext, mayReplace);
                body.AnyUsesResult |= usesResult;
                break;
        }
    }

    /// <summary>
    /// Adds the access of <paramref name="actor"/> to <paramref name="set"/>. An access that every remembered one is
    /// ordered before replaces them (when <paramref name="mayReplace"/>); otherwise the set grows to the lanes of one warp
    /// or becomes a multi set.
    /// </summary>
    public static void Add(ref RaceSet set, in RaceActor actor, RaceExt? ext, bool mayReplace)
    {
        if (set.Form == RaceSetForm.Empty)
        {
            set = RaceSet.OfSingle(actor.Warp, actor.Lane, actor.Clock, actor.Site);
            return;
        }

        if (set.Form == RaceSetForm.Multi)
        {
            // The two witnesses stay: the first of each of two warps
            return;
        }

        if (mayReplace && IsBefore(actor, ext, set))
        {
            Release(ref set, ext);
            set = RaceSet.OfSingle(actor.Warp, actor.Lane, actor.Clock, actor.Site);
            return;
        }

        if (set.Warp != actor.Warp)
        {
            MakeMulti(ref set, actor, ext);
            return;
        }

        if (set.Form == RaceSetForm.Single && set.Lane == actor.Lane)
        {
            // The same thread again: its later clock covers the earlier one
            set.Clock = actor.Clock;
            set.Site = actor.Site;
            return;
        }

        if (ext is null)
        {
            throw new InvalidOperationException("A set of lanes needs the extension of the element.");
        }

        if (set.Form == RaceSetForm.Single)
        {
            var index = ext.NewSet();
            ext.SetMask[index] = 1u << set.Lane;
            ext.SetClock[(index * 32) + set.Lane] = set.Clock;
            ext.SetSite[(index * 32) + set.Lane] = set.Site;
            set.Form = RaceSetForm.LaneSet;
            set.SetIndex = index;
        }

        ext.SetMask[set.SetIndex] |= 1u << actor.Lane;
        ext.SetClock[(set.SetIndex * 32) + actor.Lane] = actor.Clock;
        ext.SetSite[(set.SetIndex * 32) + actor.Lane] = actor.Site;
    }

    /// <summary>Empties <paramref name="set"/> and gives back its lane set.</summary>
    public static void Release(ref RaceSet set, RaceExt? ext)
    {
        if (set.Form == RaceSetForm.LaneSet && ext is not null)
        {
            ext.FreeSet(set.SetIndex);
        }

        set = default;
    }

    private static void MakeMulti(ref RaceSet set, in RaceActor actor, RaceExt? ext)
    {
        byte lane = set.Lane;
        var site = set.Site;
        if (set.Form == RaceSetForm.LaneSet && ext is not null)
        {
            // The first lane of the set stands for it
            var mask = ext.SetMask[set.SetIndex];
            lane = (byte)System.Numerics.BitOperations.TrailingZeroCount(mask);
            site = ext.SetSite[(set.SetIndex * 32) + lane];
            ext.FreeSet(set.SetIndex);
        }

        set = new RaceSet
        {
            Form = RaceSetForm.Multi,
            Warp = set.Warp,
            Lane = lane,
            Site = site,
            Warp2 = (byte)actor.Warp,
            Lane2 = (byte)actor.Lane,
            Site2 = actor.Site
        };
    }

    private static bool AllLanesOrdered(in RaceActor actor, RaceExt? ext, int index)
    {
        if (ext is null)
        {
            return false;
        }

        var mask = ext.SetMask[index];
        for (var lane = 0; lane < 32; lane++)
        {
            if ((mask & (1u << lane)) != 0 && !actor.Detector.IsOrdered(actor.Tid, lane, ext.SetClock[(index * 32) + lane]))
            {
                return false;
            }
        }

        return true;
    }
}
