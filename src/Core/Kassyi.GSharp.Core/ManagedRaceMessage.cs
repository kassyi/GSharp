using System.Globalization;
using System.Text;

namespace Kassyi.GSharp.Core;

/// <summary>
/// The text of a <see cref="GpuDataRaceException"/>: the memory, the two accesses in the order of their threads (so that
/// the text does not depend on which of the two the detector met second), and what orders them. It holds no address,
/// which changes from run to run.
/// </summary>
internal static class ManagedRaceMessage
{
    /// <summary>Builds the text of the race between the access of <paramref name="actor"/> and an earlier one.</summary>
    /// <param name="detector">The detector, which knows the block and the sites.</param>
    /// <param name="actor">The thread that made the access that found the race, and what it does.</param>
    /// <param name="witness">Where the earlier access was found.</param>
    /// <param name="witnessFamily">The family of the atomic updates in the earlier access, or -1.</param>
    /// <param name="witnessTid">The thread of the earlier access.</param>
    /// <param name="witnessSite">The site of the earlier access.</param>
    /// <param name="location">The element.</param>
    /// <returns>The text.</returns>
    public static string Build(ManagedRaceDetector detector, in RaceActor actor, RaceWitnessKind witness, int witnessFamily,
        int witnessTid, int witnessSite, in RaceLocation location)
    {
        var mine = (Tid: actor.Tid, Site: actor.Site, Label: Label(actor.Op, actor.Family));
        var other = (Tid: witnessTid, Site: witnessSite, Label: Label(witness, witnessFamily));
        var (first, second) = mine.Tid <= other.Tid ? (mine, other) : (other, mine);

        var text = new StringBuilder();
        text.Append("G#: data race on ").Append(Describe(location)).Append(" in block (")
            .Append(detector.BlockIndexX.ToString(CultureInfo.InvariantCulture)).Append(", ")
            .Append(detector.BlockIndexY.ToString(CultureInfo.InvariantCulture)).Append(", ")
            .Append(detector.BlockIndexZ.ToString(CultureInfo.InvariantCulture)).Append("):\n");
        AppendAccess(text, detector, first).Append('\n');
        AppendAccess(text, detector, second).Append('\n');
        text.Append("No barrier and no Gpu.SyncWarp orders these accesses, so the GPU leaves the result undefined.\n");

        if ((first.Tid >> 5) != (second.Tid >> 5))
        {
            text.Append("Put Gpu.SyncThreads() between them.");
        }
        else
        {
            text.Append("Put Gpu.SyncWarp(mask) with both lanes in the mask between them, or Gpu.SyncThreads(). ")
                .Append("A shuffle, vote or reduction does not order memory.");
        }

        var mineAtomic = actor.Op is RaceOp.Load or RaceOp.Atomic;
        var otherAtomic = witness is RaceWitnessKind.AtomicRead or RaceWitnessKind.AtomicUpdate;
        if (actor.Op == RaceOp.Write && witness == RaceWitnessKind.Write)
        {
            text.Append(" If both threads update the location, use an atomic operation (Interlocked or Gpu.Atomic*); ")
                .Append("if every thread writes the same value, use Interlocked.Exchange.");
        }
        else if (mineAtomic != otherAtomic)
        {
            text.Append(" Or make the other access atomic as well (Interlocked.Read for a read, ")
                .Append("Interlocked.Exchange for a write).");
        }

        return text.ToString();
    }

    private static StringBuilder AppendAccess(StringBuilder text, ManagedRaceDetector detector,
        (int Tid, int Site, string Label) access)
    {
        text.Append("  ").Append(access.Label).Append(" at ");
        if (detector.TryResolveSite(access.Site, out var place))
        {
            text.Append(place.File).Append('(').Append(place.Line.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(place.Column.ToString(CultureInfo.InvariantCulture)).Append(") in ").Append(place.Member);
        }
        else
        {
            text.Append("<unknown site>");
        }

        var dimX = Math.Max(detector.BlockDimX, 1);
        var dimY = Math.Max(detector.BlockDimY, 1);
        return text.Append(" by thread (")
            .Append((access.Tid % dimX).ToString(CultureInfo.InvariantCulture)).Append(", ")
            .Append((access.Tid / dimX % dimY).ToString(CultureInfo.InvariantCulture)).Append(", ")
            .Append((access.Tid / (dimX * dimY)).ToString(CultureInfo.InvariantCulture)).Append(") (warp ")
            .Append((access.Tid >> 5).ToString(CultureInfo.InvariantCulture)).Append(", lane ")
            .Append((access.Tid & 31).ToString(CultureInfo.InvariantCulture)).Append(')');
    }

    private static string Describe(in RaceLocation location)
    {
        var range = location.Range;
        var part = range.FindPart(location.Address);
        var size = range.Granule.ToString(CultureInfo.InvariantCulture) + " bytes";
        var offset = ((long)(location.Address - part.Start)).ToString(CultureInfo.InvariantCulture);
        return part.Kind switch
        {
            // Two regions of shared memory have a byte 12 each: a named region says which
            RaceRangeKind.SharedMemory when part.Name != ManagedRaceDetector.SharedMemoryName =>
                $"byte {offset} of shared memory region {part.Name} ({size})",
            RaceRangeKind.SharedMemory => $"byte {offset} of shared memory ({size})",
            RaceRangeKind.DeviceHeap => $"byte {offset} of a block of the device heap ({size})",
            _ => DescribeArgument(range, location)
        };
    }

    // The element of the argument that holds the address, counted from the start of that argument and in its own unit
    private static string DescribeArgument(RaceRange range, in RaceLocation location)
    {
        var part = range.FindPart(location.Address);
        var element = (long)(location.Address - part.Start) / part.Granule;
        return $"element {element.ToString(CultureInfo.InvariantCulture)} of {part.Name} " +
            $"({part.Granule.ToString(CultureInfo.InvariantCulture)} bytes)";
    }

    private static string Label(RaceOp op, int family) => op switch
    {
        RaceOp.Read => "read",
        RaceOp.Write => "write",
        RaceOp.Load => "atomic read",
        _ => FamilyLabel(family)
    };

    private static string Label(RaceWitnessKind kind, int family) => kind switch
    {
        RaceWitnessKind.Write => "write",
        RaceWitnessKind.Read => "read",
        RaceWitnessKind.AtomicRead => "atomic read",
        _ => FamilyLabel(family)
    };

    private static string FamilyLabel(int family) =>
        family < 0 ? "atomic update" : "atomic " + ((ManagedRaceAtomicFamily)family).ToString();
}
