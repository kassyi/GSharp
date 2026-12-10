#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Runtime.Aot;

namespace Kassyi.GSharp.Tests.Cpu.Runtime;

/// <summary>
/// A race detector with one pinned array of 4096 <see cref="int"/> registered as the range <c>a</c>, and a table of sites
/// to name accesses by, for the tests that feed the detector chosen accesses in a chosen order.
/// </summary>
/// <remarks>
/// Threads are numbered as in a block: the lanes of warp 0 are 0 to 31, those of warp 1 are 32 to 63. An access is to an
/// element of the array (4 bytes), or to a byte range of an element.
/// </remarks>
internal sealed class RaceDetectorRig
{
    /// <summary>The number of elements of the array.</summary>
    public const int Elements = 4096;

    private readonly int[] _ints = GC.AllocateArray<int>(Elements, pinned: true);
    private readonly List<ManagedRaceSite> _sites = [new("<none>", 0, 0, string.Empty, ManagedRaceAccessKind.Read)];

    public RaceDetectorRig(bool beginBlock = true)
    {
        Base = Marshal.UnsafeAddrOfPinnedArrayElement(_ints, 0);
        Probe.SetSiteResolver(site => site > 0 && site < _sites.Count ? _sites[site] : null);
        Probe.BeginLaunch(new ManagedRaceRange(Base, Elements * sizeof(int), sizeof(int), "a"));
        if (beginBlock)
        {
            Probe.BeginBlock();
        }
    }

    /// <summary>The detector under test.</summary>
    public ManagedRaceProbe Probe { get; } = new();

    /// <summary>The address of the first element.</summary>
    public nint Base { get; }

    /// <summary>The address of the element <paramref name="element"/>.</summary>
    public nint At(int element) => Base + (element * sizeof(int));

    /// <summary>Registers a site and returns its number.</summary>
    public int Site(string file, int line, int column, string member, ManagedRaceAccessKind kind)
    {
        _sites.Add(new ManagedRaceSite(file, line, column, member, kind));
        return _sites.Count - 1;
    }

    /// <summary>Thread <paramref name="tid"/> writes the element.</summary>
    public void Write(int tid, int element, int site = 0) => Probe.Write(tid, At(element), sizeof(int), site);

    /// <summary>Thread <paramref name="tid"/> reads the element.</summary>
    public void Read(int tid, int element, int site = 0) => Probe.Read(tid, At(element), sizeof(int), site);

    /// <summary>Thread <paramref name="tid"/> writes <paramref name="size"/> bytes at <paramref name="byteOffset"/> of the array.</summary>
    public void WriteBytes(int tid, int byteOffset, int size, int site = 0) =>
        Probe.Write(tid, Base + byteOffset, size, site);

    /// <summary>Thread <paramref name="tid"/> reads <paramref name="size"/> bytes at <paramref name="byteOffset"/> of the array.</summary>
    public void ReadBytes(int tid, int byteOffset, int size, int site = 0) =>
        Probe.Read(tid, Base + byteOffset, size, site);

    /// <summary>Thread <paramref name="tid"/> adds to the element atomically, <paramref name="size"/> bytes wide.</summary>
    public void Add(int tid, int element, int size = sizeof(int), bool usesResult = false, int site = 0) =>
        Probe.Atomic(tid, At(element), size, ManagedRaceAtomicFamily.Add, 1, 0, usesResult, site);

    /// <summary>Thread <paramref name="tid"/> runs an atomic operation of the family on the element.</summary>
    public void Atomic(int tid, int element, ManagedRaceAtomicFamily family, ulong operand = 1, bool usesResult = false) =>
        Probe.Atomic(tid, At(element), sizeof(int), family, operand, 0, usesResult);
}
