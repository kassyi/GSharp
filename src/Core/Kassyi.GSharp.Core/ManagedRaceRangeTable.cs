namespace Kassyi.GSharp.Core;

/// <summary>What a range of the race detector holds, which the text of a report names it by.</summary>
internal enum RaceRangeKind
{
    /// <summary>The data of an argument of the launch (an array, a span or a reference).</summary>
    Argument,

    /// <summary>A region of the shared memory of the block.</summary>
    SharedMemory,

    /// <summary>A block that device code took from the device heap.</summary>
    DeviceHeap
}

/// <summary>
/// A part that moved: the bytes [<paramref name="OldStart"/>, <paramref name="OldEnd"/>) were copied to
/// <paramref name="NewStart"/>. <see cref="None"/> is no move.
/// </summary>
internal readonly record struct RaceMove(nint OldStart, nint OldEnd, nint NewStart)
{
    /// <summary>No part moved.</summary>
    public static RaceMove None => default;

    /// <summary>Whether the byte at <paramref name="address"/> is in the part that moved.</summary>
    public bool Contains(nint address) => address >= OldStart && address < OldEnd;

    /// <summary>The address that the byte at <paramref name="address"/> has after the move.</summary>
    public nint Map(nint address) => Contains(address) ? address - OldStart + NewStart : address;
}

/// <summary>One range as it was registered, before overlapping ranges are merged.</summary>
internal readonly record struct RaceRangePart(nint Start, nint End, int Granule, string Name, RaceRangeKind Kind);

/// <summary>
/// A range of memory that the detector checks: one registered range, or several overlapping ones merged into one. Its
/// pages are the shadow of its elements and are taken the first time an element of the page is touched.
/// </summary>
internal sealed class RaceRange
{
    /// <summary>The address of the first byte.</summary>
    public nint Start;

    /// <summary>The address after the last byte.</summary>
    public nint End;

    /// <summary>The unit that a race is told apart in, in bytes.</summary>
    public int Granule;

    /// <summary>The ranges that were registered, which a merged range names the element by.</summary>
    public RaceRangePart[] Parts = [];

    /// <summary>The pages of the shadow, one for each 1024 elements; a page is null until an element of it is touched.</summary>
    public RacePage?[] Pages = [];

    /// <summary>The kind of the first part.</summary>
    public RaceRangeKind Kind => Parts[0].Kind;

    /// <summary>The range of the part that names the byte at <paramref name="address"/>: the innermost one.</summary>
    /// <param name="address">An address in the range.</param>
    /// <returns>The part with the greatest start among those that hold the address.</returns>
    public RaceRangePart FindPart(nint address)
    {
        var best = default(RaceRangePart);
        var found = false;
        foreach (var part in Parts)
        {
            if (part.Start <= address && address < part.End && (!found || part.Start > best.Start))
            {
                best = part;
                found = true;
            }
        }

        return found ? best : Parts[0];
    }

    /// <summary>Whether <paramref name="other"/> is the same range: the same bytes, unit and parts.</summary>
    public bool SameAs(RaceRange other)
    {
        if (Start != other.Start || End != other.End || Granule != other.Granule || Parts.Length != other.Parts.Length)
        {
            return false;
        }

        for (var i = 0; i < Parts.Length; i++)
        {
            if (Parts[i] != other.Parts[i])
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// The ranges that the detector checks, sorted by start with the overlapping ones merged, as the detector reads them
/// without a lock: it never changes one, it replaces it.
/// </summary>
internal sealed class RaceRangeSnapshot(RaceRange[] ranges)
{
    /// <summary>The empty table.</summary>
    public static readonly RaceRangeSnapshot Empty = new([]);

    /// <summary>The ranges, sorted by start, none overlapping another.</summary>
    public readonly RaceRange[] Ranges = ranges;

    /// <summary>The lowest address of any range, <see cref="nint.MaxValue"/> when there is none.</summary>
    public readonly nint Min = ranges.Length == 0 ? nint.MaxValue : ranges[0].Start;

    /// <summary>The address after the highest byte of any range, 0 when there is none.</summary>
    public readonly nint Max = ranges.Length == 0 ? 0 : ranges[^1].End;

    /// <summary>Finds the first range that ends after <paramref name="address"/>: the one that holds it, or the next one.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The range, or null when every range ends at or before the address.</returns>
    public RaceRange? FindFrom(nint address)
    {
        int low = 0, high = Ranges.Length;
        while (low < high)
        {
            var mid = (low + high) >> 1;
            if (Ranges[mid].End <= address)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low < Ranges.Length ? Ranges[low] : null;
    }

    /// <summary>Finds the range that holds <paramref name="address"/>.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The range, or null when no range holds it.</returns>
    public RaceRange? Find(nint address)
    {
        int low = 0, high = Ranges.Length - 1;
        while (low <= high)
        {
            var mid = (low + high) >> 1;
            var range = Ranges[mid];
            if (address < range.Start)
            {
                high = mid - 1;
            }
            else if (address >= range.End)
            {
                low = mid + 1;
            }
            else
            {
                return range;
            }
        }

        return null;
    }
}

/// <summary>
/// Builds the table of ranges from the ranges that were registered: sorts them by start and merges the ones that overlap
/// (<c>Fill(a, a)</c> passes the same array twice, and <c>a</c> with <c>a.AsSpan(2, 4)</c> overlap) into one range, whose
/// unit is the greatest common divisor of the units and of the distances between the starts, so that every element of
/// every part is a whole number of its elements. The parts of a range are sorted by start, and the ones with the same
/// start stay in the order they were registered in.
/// </summary>
/// <remarks>
/// The table changes by one part at a time too (<see cref="FindOverlap"/>, <see cref="MergeWith"/>,
/// <see cref="WithoutPart"/>): only the ranges that the part touches are built again, the others are the same objects,
/// so a registration or a removal costs the copy of the table, not the build of all of it.
/// </remarks>
internal static class ManagedRaceRangeBuilder
{
    /// <summary>Whether the table keeps <paramref name="part"/>: a range of no bytes, at address 0 or with no unit is left out.</summary>
    /// <param name="part">The registered range.</param>
    /// <returns>Whether it is kept.</returns>
    public static bool IsValid(in RaceRangePart part) => part.Start != 0 && part.End > part.Start && part.Granule > 0;

    /// <summary>Builds the ranges of <paramref name="parts"/>.</summary>
    /// <param name="parts">The registered ranges, in any order; a range of no bytes is left out.</param>
    /// <returns>The merged ranges, sorted by start, with no pages yet.</returns>
    public static RaceRange[] Build(List<RaceRangePart> parts)
    {
        var valid = new List<RaceRangePart>(parts.Count);
        foreach (var part in parts)
        {
            if (IsValid(part))
            {
                valid.Add(part);
            }
        }

        // The registration order breaks the tie of two parts with the same start
        var order = new int[valid.Count];
        for (var i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (a, b) =>
        {
            var byStart = valid[a].Start.CompareTo(valid[b].Start);
            return byStart != 0 ? byStart : a.CompareTo(b);
        });
        var sorted = new List<RaceRangePart>(order.Length);
        foreach (var index in order)
        {
            sorted.Add(valid[index]);
        }

        return Group(sorted);
    }

    /// <summary>Finds the ranges of a table that a part with the bytes [<paramref name="start"/>, <paramref name="end"/>) overlaps.</summary>
    /// <param name="ranges">The table: sorted by start, none overlapping another.</param>
    /// <param name="start">The address of the first byte of the part.</param>
    /// <param name="end">The address after its last byte.</param>
    /// <param name="first">The index of the first range that ends after <paramref name="start"/>: the first one that overlaps, or the place the part goes to when none does.</param>
    /// <param name="last">The index after the last range that starts before <paramref name="end"/> (equal to <paramref name="first"/> when none overlaps).</param>
    public static void FindOverlap(RaceRange[] ranges, nint start, nint end, out int first, out int last)
    {
        first = FirstEndingAfter(ranges, start);
        last = first;
        while (last < ranges.Length && ranges[last].Start < end)
        {
            last++;
        }
    }

    /// <summary>Finds the index of the first range of a table that ends after <paramref name="address"/>.</summary>
    /// <param name="ranges">The table.</param>
    /// <param name="address">The address.</param>
    /// <returns>The index, which is the length of the table when every range ends at or before the address.</returns>
    public static int FirstEndingAfter(RaceRange[] ranges, nint address)
    {
        int low = 0, high = ranges.Length;
        while (low < high)
        {
            var mid = (low + high) >> 1;
            if (ranges[mid].End <= address)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    /// <summary>Builds the one range that <paramref name="part"/> and the ranges [<paramref name="first"/>, <paramref name="last"/>) make together.</summary>
    /// <param name="ranges">The table.</param>
    /// <param name="first">The index of the first range that the part overlaps.</param>
    /// <param name="last">The index after the last one.</param>
    /// <param name="part">The part that is added.</param>
    /// <returns>The merged range, with no pages yet.</returns>
    public static RaceRange MergeWith(RaceRange[] ranges, int first, int last, in RaceRangePart part)
    {
        var group = new List<RaceRangePart>();
        for (var i = first; i < last; i++)
        {
            group.AddRange(ranges[i].Parts);
        }

        // After the parts that start at or before it: the newest of the parts with the same start
        var at = group.Count;
        while (at > 0 && group[at - 1].Start > part.Start)
        {
            at--;
        }

        group.Insert(at, part);
        return Merge(group);
    }

    /// <summary>Finds the part of a range that starts at <paramref name="start"/>.</summary>
    /// <param name="range">The range.</param>
    /// <param name="start">The address that the part was registered at.</param>
    /// <returns>The index of the first of the parts that start there (the one registered first), or -1 when there is none.</returns>
    public static int IndexOfPart(RaceRange range, nint start)
    {
        for (var i = 0; i < range.Parts.Length; i++)
        {
            if (range.Parts[i].Start == start)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Builds the ranges that the parts of <paramref name="range"/> make without one of them (the rest may no longer touch).</summary>
    /// <param name="range">The range.</param>
    /// <param name="partIndex">The index of the part that goes.</param>
    /// <returns>The ranges that take its place, sorted by start, with no pages yet; none when it was the only part.</returns>
    public static RaceRange[] WithoutPart(RaceRange range, int partIndex)
    {
        var rest = new List<RaceRangePart>(range.Parts.Length - 1);
        for (var i = 0; i < range.Parts.Length; i++)
        {
            if (i != partIndex)
            {
                rest.Add(range.Parts[i]);
            }
        }

        return Group(rest);
    }

    // The parts, sorted by start: one range for each run of parts that overlap
    private static RaceRange[] Group(List<RaceRangePart> sorted)
    {
        var ranges = new List<RaceRange>();
        var group = new List<RaceRangePart>();
        var end = nint.Zero;
        foreach (var part in sorted)
        {
            if (group.Count > 0 && part.Start >= end)
            {
                ranges.Add(Merge(group));
                group.Clear();
            }

            end = group.Count == 0 ? part.End : (part.End > end ? part.End : end);
            group.Add(part);
        }

        if (group.Count > 0)
        {
            ranges.Add(Merge(group));
        }

        return [.. ranges];
    }

    private static RaceRange Merge(List<RaceRangePart> group)
    {
        var start = group[0].Start;
        var end = start;
        var granule = 0L;
        foreach (var part in group)
        {
            end = part.End > end ? part.End : end;
            granule = Gcd(granule, part.Granule);
            granule = Gcd(granule, (long)(part.Start - start));
        }

        var range = new RaceRange
        {
            Start = start,
            End = end,
            Granule = (int)granule,
            Parts = [.. group]
        };
        // Wide: a merged range can hold more elements than an int does, and the count plus a page rounds past int.MaxValue
        // for an argument that is nearly that large
        var elements = ((long)(end - start) + granule - 1) / granule;
        range.Pages = new RacePage?[checked((int)((elements + RacePage.Elements - 1) / RacePage.Elements))];
        return range;
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }
}
