namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// The grouping of <see cref="HostAliasGroups.Find"/>: the extent, copy directions, conversion and device alignment of
/// each group of overlapping arguments, and the checks that a group can share one copy.
/// </summary>
internal static class HostAliasGrouping
{
    // The widest alignment that a device element needs (a 16-byte vector type)
    private const int MaxAlignment = 16;

    private const int F = HostAliasGroups.RangeFields;

    // The way out for a view the kernel only reads: it is not copied apart from an argument that the kernel can write
    private const string ReadOnlyHint =
        "Arguments that the kernel only reads never share a copy; one that overlaps an argument that the kernel " +
        "writes, pins or takes the address of does, so copy it (for example with ToArray()).";

    // The extent, the copy directions, the conversion and the device alignment of group g, and the host and device
    // offset of each member in it
    internal static HostAliasGroup BuildGroup(ReadOnlySpan<nint> ranges, ReadOnlySpan<byte> traits, string names,
        int[] groupOf, int g, nint[] offsets, nint[] deviceOffsets)
    {
        var group = new HostAliasGroup { KernelGetsCopy = true, ViewsOnly = true, Alignment = 1, Leader = -1 };
        group.Names = JoinNames(names, groupOf, g);
        nint start = 0;
        nint end = 0;
        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] != g)
            {
                continue;
            }

            var address = ranges[i * F];
            AddElementType(ref group, ranges, i);
            if (group.Leader < 0 || address < start)
            {
                group.Leader = i;
                start = address;
            }

            end = Math.Max(end, address + ranges[(i * F) + 1]);
            group.CopiesIn |= (traits[i] & HostAliasGroups.CopiesIn) != 0;
            group.CopiesBack |= (traits[i] & HostAliasGroups.CopiesBack) != 0;
            group.ViewsOnly &= (traits[i] & HostAliasGroups.SpanView) != 0;
            group.KernelGetsCopy &= (traits[i] & (HostAliasGroups.CopiesIn | HostAliasGroups.CopiesBack)) ==
                HostAliasGroups.CopiesIn;
            group.Alignment = Math.Max(group.Alignment, GetAlignment(ranges, i));
        }

        if (group.ConversionKey >= HostAliasHeldArrays.HeldConversionKey ||
            (group.ConversionKey != 0 && group.DeviceElementSize <= 0))
        {
            throw new NotSupportedException(
                $"The arguments '{group.Names}' overlap one memory through struct fields whose elements are " +
                "converted between the host and device layouts, so no device region converts them together.");
        }

        group.Length = end - start;
        SetOffsets(ref group, ranges, groupOf, g, start, offsets, deviceOffsets);
        group.Shift = GetShift(ranges, groupOf, g, deviceOffsets, group.Alignment, group.Names);
        return group;
    }

    // The conversion of the group is that of its first member; every other member must share it: the same conversion
    // (0 for bytes the device reads as they are) and, for a converted element, the same host and device sizes
    private static void AddElementType(ref HostAliasGroup group, ReadOnlySpan<nint> ranges, int i)
    {
        var key = (int)ranges[(i * F) + 5];
        var hostSize = ranges[(i * F) + 2];
        var deviceSize = ranges[(i * F) + 3];
        if (group.Leader < 0)
        {
            group.ConversionKey = key;
            group.HostElementSize = hostSize;
            group.DeviceElementSize = deviceSize;
            return;
        }

        if (key != group.ConversionKey ||
            (key != 0 && (hostSize != group.HostElementSize || deviceSize != group.DeviceElementSize)))
        {
            throw new NotSupportedException(
                $"The arguments '{group.Names}' overlap one memory, and the host and device layouts of their " +
                "elements differ in different ways, so no device region holds the bytes of all of them. Use an " +
                "element type whose device layout is its host layout, or copy one of the arguments. " +
                ReadOnlyHint);
        }
    }

    // The byte offset of each member from the start of the group, on the host and on the device: the same for bytes the
    // device reads as they are, scaled from host to device elements for a converted group
    private static void SetOffsets(ref HostAliasGroup group, ReadOnlySpan<nint> ranges, int[] groupOf, int g,
        nint start, nint[] offsets, nint[] deviceOffsets)
    {
        var converted = group.ConversionKey != 0;
        if (converted && group.Length % group.HostElementSize != 0)
        {
            throw NotAtElementBoundaries(group.Names);
        }

        group.DeviceLength = converted
            ? group.Length / group.HostElementSize * group.DeviceElementSize
            : group.Length;
        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] != g)
            {
                continue;
            }

            offsets[i] = ranges[i * F] - start;
            if (converted && offsets[i] % group.HostElementSize != 0)
            {
                throw NotAtElementBoundaries(group.Names);
            }

            deviceOffsets[i] = converted ? offsets[i] / group.HostElementSize * group.DeviceElementSize : offsets[i];
        }
    }

    private static NotSupportedException NotAtElementBoundaries(string names) =>
        new($"The arguments '{names}' overlap one memory at offsets that are not element boundaries of their " +
            "converted elements, so no device region holds the elements of all of them. Use an element type whose " +
            "device layout is its host layout, or copy one of the arguments. " + ReadOnlyHint);

    internal static NotSupportedException NotAligned(string names) =>
        new($"The arguments '{names}' overlap one memory at offsets that are not aligned for all of their element " +
            "types. The GPU reads an element only at an address aligned for its type, and C# leaves a misaligned " +
            "view to the platform (MemoryMarshal.Cast). Pass views whose offsets differ by a multiple of the " +
            "element alignment, or copy one of them.");

    // Checks that every group of overlapping arguments has a device alignment shift under deviceAlignments, skipping
    // any group that contains a CUDA-converted member (deviceAlignments[i] < 0): a homogeneous converted group scales
    // element offsets by DeviceSize (a multiple of its device alignment), and a mixed group is rejected on CUDA
    internal static void ThrowIfNoDeviceAlignment(ReadOnlySpan<nint> ranges, ReadOnlySpan<byte> traits, string names,
        ReadOnlySpan<int> deviceAlignments)
    {
        var count = traits.Length;
        var parent = Unite(ranges, traits);
        var groupOf = NumberGroups(parent, out var groupCount);
        var offsets = new nint[count];
        for (var g = 0; g < groupCount; g++)
        {
            CheckGroupDeviceAlignment(ranges, groupOf, g, offsets, names, deviceAlignments);
        }
    }

    private static void CheckGroupDeviceAlignment(ReadOnlySpan<nint> ranges, int[] groupOf, int g, nint[] offsets,
        string names, ReadOnlySpan<int> deviceAlignments)
    {
        nint start = 0;
        var hasLeader = false;
        var alignment = 1;
        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] != g)
            {
                continue;
            }

            if (i < deviceAlignments.Length && deviceAlignments[i] < 0)
            {
                return;
            }

            var address = ranges[i * F];
            if (!hasLeader || address < start)
            {
                start = address;
                hasLeader = true;
            }

            alignment = Math.Max(alignment, GetDeviceAlignment(ranges, i, deviceAlignments));
        }

        nint shift = -1;
        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] != g)
            {
                continue;
            }

            offsets[i] = ranges[i * F] - start;
            if (shift < 0 && GetDeviceAlignment(ranges, i, deviceAlignments) == alignment)
            {
                shift = -offsets[i] & (alignment - 1);
            }
        }

        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] == g &&
                ((shift + offsets[i]) & (GetDeviceAlignment(ranges, i, deviceAlignments) - 1)) != 0)
            {
                throw NotAligned(JoinNames(names, groupOf, g));
            }
        }
    }

    // The shift s past an aligned address at which every member m of group g starts aligned: (s + offset(m)) is a
    // multiple of the alignment of m. Alignments are powers of two, so the widest one fixes s and the others must agree
    private static nint GetShift(ReadOnlySpan<nint> ranges, int[] groupOf, int g, nint[] deviceOffsets, int alignment,
        string names)
    {
        nint shift = -1;
        for (var i = 0; i < groupOf.Length && shift < 0; i++)
        {
            if (groupOf[i] == g && GetAlignment(ranges, i) == alignment)
            {
                shift = -deviceOffsets[i] & (alignment - 1);
            }
        }

        for (var i = 0; i < groupOf.Length; i++)
        {
            if (groupOf[i] == g && ((shift + deviceOffsets[i]) & (GetAlignment(ranges, i) - 1)) != 0)
            {
                throw NotAligned(names);
            }
        }

        return shift;
    }

    private static int GetDeviceAlignment(ReadOnlySpan<nint> ranges, int i, ReadOnlySpan<int> deviceAlignments)
    {
        if (i >= deviceAlignments.Length)
        {
            return GetAlignment(ranges, i);
        }

        var given = deviceAlignments[i];
        if (given > 0)
        {
            return Math.Min(given, MaxAlignment);
        }

        return DeriveAlignmentFromHostSize(ranges, i);
    }

    // The device alignment of the elements of argument i: the one the launcher passes, or, when it passes 0, the
    // lowest set bit of the element size, at most MaxAlignment
    private static int GetAlignment(ReadOnlySpan<nint> ranges, int i)
    {
        var given = ranges[(i * F) + 4];
        if (given > 0)
        {
            return (int)Math.Min(given, MaxAlignment);
        }

        return DeriveAlignmentFromHostSize(ranges, i);
    }

    private static int DeriveAlignmentFromHostSize(ReadOnlySpan<nint> ranges, int i)
    {
        var elementSize = ranges[(i * F) + 2];
        if (elementSize <= 0)
        {
            return 1;
        }

        var lowest = (int)(elementSize & -elementSize);
        return lowest is <= 0 or > MaxAlignment ? MaxAlignment : lowest;
    }

    // Union-find over the arguments: parent[i] leads to the root of the arguments that overlap argument i, directly or
    // through others
    internal static int[] Unite(ReadOnlySpan<nint> ranges, ReadOnlySpan<byte> traits)
    {
        var count = traits.Length;
        var parent = new int[count];
        for (var i = 0; i < count; i++)
        {
            parent[i] = i;
        }

        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                if (HostAliasGroups.Joins(ranges, traits, i, j))
                {
                    parent[Root(parent, j)] = Root(parent, i);
                }
            }
        }

        return parent;
    }

    // The group of each argument, numbered in the order of their first members, or -1 for an argument that overlaps
    // none
    internal static int[] NumberGroups(int[] parent, out int groupCount)
    {
        var count = parent.Length;
        var groupOf = new int[count];
        var groupOfRoot = new int[count];
        groupOfRoot.AsSpan().Fill(-1);
        groupCount = 0;
        for (var i = 0; i < count; i++)
        {
            groupOf[i] = -1;
            var root = Root(parent, i);
            if (root == i && !HasOtherMember(parent, i))
            {
                continue;
            }

            if (groupOfRoot[root] < 0)
            {
                groupOfRoot[root] = groupCount++;
            }

            groupOf[i] = groupOfRoot[root];
        }

        return groupOf;
    }

    private static int Root(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    private static bool HasOtherMember(int[] parent, int root)
    {
        for (var k = 0; k < parent.Length; k++)
        {
            if (k != root && Root(parent, k) == root)
            {
                return true;
            }
        }

        return false;
    }

    // The names of the members of group g, from the comma-separated parameter names
    private static string JoinNames(string names, int[] groupOf, int g)
    {
        var joined = "";
        var rest = names.AsSpan();
        for (var i = 0; i < groupOf.Length; i++)
        {
            var comma = rest.IndexOf(',');
            var name = comma < 0 ? rest : rest[..comma];
            rest = comma < 0 ? [] : rest[(comma + 1)..];
            if (groupOf[i] == g)
            {
                joined = joined.Length == 0 ? name.ToString() : $"{joined}', '{name}";
            }
        }

        return joined;
    }
}
