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
/// every part is a whole number of its elements.
/// </summary>
internal static class ManagedRaceRangeBuilder
{
    /// <summary>Builds the ranges of <paramref name="parts"/>.</summary>
    /// <param name="parts">The registered ranges, in any order; a range of no bytes is left out.</param>
    /// <returns>The merged ranges, sorted by start, with no pages yet.</returns>
    public static RaceRange[] Build(List<RaceRangePart> parts)
    {
        var sorted = new List<RaceRangePart>(parts.Count);
        foreach (var part in parts)
        {
            if (part.Start != 0 && part.End > part.Start && part.Granule > 0)
            {
                sorted.Add(part);
            }
        }

        sorted.Sort(static (a, b) => a.Start.CompareTo(b.Start));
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
        var elements = (int)(((long)(end - start) + granule - 1) / granule);
        range.Pages = new RacePage?[(elements + RacePage.Elements - 1) / RacePage.Elements];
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
