using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.GSharp.Core;

// The shadow memory of the race detector (ManagedRaceDetector): for every element of a registered range, the accesses of
// the current epoch that later accesses must be ordered after. An element of a page is one RaceEntry; what does not fit
// into it (several lanes, several warps, atomic operations, an access to part of the element) moves into a RaceExt.

/// <summary>The kind of a set of accesses an element remembers.</summary>
internal enum RaceSetForm : byte
{
    /// <summary>No access.</summary>
    Empty = 0,

    /// <summary>One access: <see cref="RaceSet.Warp"/>, <see cref="RaceSet.Lane"/>, <see cref="RaceSet.Clock"/>.</summary>
    Single = 1,

    /// <summary>Several lanes of one warp, kept in the set <see cref="RaceSet.SetIndex"/> of the extension.</summary>
    LaneSet = 2,

    /// <summary>Accesses of two or more warps: no later access of the epoch is ordered after all of them.</summary>
    Multi = 3
}

/// <summary>
/// The accesses of one kind (read, write, atomic read, atomic update) that an element remembers in the epoch, or just
/// enough of them to tell that a later access is not ordered after all of them.
/// </summary>
internal struct RaceSet
{
    /// <summary>What the set holds.</summary>
    public RaceSetForm Form;

    /// <summary>The warp of the single access, of the lane set, and of the first witness of a multi set.</summary>
    public byte Warp;

    /// <summary>The lane of the single access, and of the first witness of a multi set.</summary>
    public byte Lane;

    /// <summary>The clock of the thread at the single access.</summary>
    public uint Clock;

    /// <summary>The site of the single access, and of the first witness of a multi set.</summary>
    public int Site;

    /// <summary>The index of the lane set in the extension.</summary>
    public int SetIndex;

    /// <summary>The warp of the second witness of a multi set: another warp than <see cref="Warp"/>.</summary>
    public byte Warp2;

    /// <summary>The lane of the second witness of a multi set.</summary>
    public byte Lane2;

    /// <summary>The site of the second witness of a multi set.</summary>
    public int Site2;

    /// <summary>Whether the set holds no access.</summary>
    public readonly bool IsEmpty => Form == RaceSetForm.Empty;

    /// <summary>A set that holds the one access.</summary>
    public static RaceSet OfSingle(int warp, int lane, uint clock, int site) => new()
    {
        Form = RaceSetForm.Single,
        Warp = (byte)warp,
        Lane = (byte)lane,
        Clock = clock,
        Site = site
    };
}

/// <summary>
/// The kind of an atomic update that the commutativity of two of them is decided by: two updates with the same key give
/// the same final value in every order. The width is part of it: an update of another width touches other bytes.
/// </summary>
internal readonly record struct AtomicKey(int Family, ulong Operand, ulong Operand2, int Width);

/// <summary>What an access of a body remembers, for one range of bytes of an element.</summary>
internal struct RaceBody
{
    /// <summary>The first byte of the range in the element.</summary>
    public int Offset;

    /// <summary>The number of bytes of the range.</summary>
    public int Length;

    /// <summary>The plain writes: always one access, the last write.</summary>
    public RaceSet Write;

    /// <summary>The plain reads since the last write.</summary>
    public RaceSet Read;

    /// <summary>The atomic reads since the last plain write.</summary>
    public RaceSet Load;

    /// <summary>The atomic updates since the last plain write.</summary>
    public RaceSet Atomic;

    /// <summary>The key of the atomic updates, when they all have the same one.</summary>
    public AtomicKey Key;

    /// <summary>Whether atomic updates with different keys are in <see cref="Atomic"/>.</summary>
    public bool KeyMixed;

    /// <summary>Whether an atomic update in <see cref="Atomic"/> used its result.</summary>
    public bool AnyUsesResult;

    /// <summary>Whether the body covers the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    public readonly bool Overlaps(int offset, int length) => Offset < offset + length && offset < Offset + Length;

    /// <summary>Whether the body is the very range [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    public readonly bool Is(int offset, int length) => Offset == offset && Length == length;
}

/// <summary>
/// The record of one element of a range, 16 bytes. Its <see cref="Word"/> carries the epoch the record belongs to, a
/// version that a writer advances, and the lock bit of a writer: a reader that finds the word unchanged and unlocked
/// after reading the other fields has read a consistent record.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RaceEntry
{
    /// <summary>The mask of the lock bit of <see cref="Word"/>.</summary>
    public const int LockBit = unchecked((int)0x80000000);

    /// <summary>The mask of the epoch in <see cref="Word"/>: the low 24 bits of the epoch, 0 for an empty record.</summary>
    public const int EpochMask = 0x00FFFFFF;

    /// <summary>The value of <see cref="WriteTid"/> and <see cref="ReadTid"/> that stands for nothing.</summary>
    public const ushort None = 0xFFFF;

    /// <summary>
    /// The value of <see cref="ReadTid"/> that stands for reads of two or more warps, whose witnesses are in the extension
    /// that <see cref="ReadClock"/> names; <see cref="WriteTid"/> still holds the last write.
    /// </summary>
    public const ushort ReadMulti = 0xFFFD;

    /// <summary>
    /// The value of <see cref="ReadTid"/> that stands for a record that is kept in the extension that
    /// <see cref="ReadClock"/> names, and nowhere else.
    /// </summary>
    public const ushort Extended = 0xFFFE;

    /// <summary>Bit 31: locked; bits 24-30: version; bits 0-23: epoch.</summary>
    public int Word;

    /// <summary>The thread of the last write, or <see cref="None"/>.</summary>
    public ushort WriteTid;

    /// <summary>The thread of the one read, <see cref="None"/>, <see cref="ReadMulti"/> or <see cref="Extended"/>.</summary>
    public ushort ReadTid;

    /// <summary>The clock of the thread at the last write.</summary>
    public uint WriteClock;

    /// <summary>The clock of the thread at the one read, or the number of the extension.</summary>
    public uint ReadClock;
}

/// <summary>The records of 1024 elements of a range, and the site of the last write and read of each.</summary>
internal sealed class RacePage
{
    /// <summary>The number of elements of a page.</summary>
    public const int Elements = 1024;

    /// <summary>The bytes one page takes: a record and two sites per element.</summary>
    public const int Bytes = Elements * (16 + 4 + 4);

    /// <summary>The records.</summary>
    public readonly RaceEntry[] Entries = new RaceEntry[Elements];

    /// <summary>The site of the last write of each element.</summary>
    public readonly int[] WriteSite = new int[Elements];

    /// <summary>The site of the one read of each element.</summary>
    public readonly int[] ReadSite = new int[Elements];

    /// <summary>Makes every element empty.</summary>
    public void Clear()
    {
        Array.Clear(Entries);
        Array.Clear(WriteSite);
        Array.Clear(ReadSite);
    }
}

/// <summary>
/// What an element remembers when it does not fit into a <see cref="RaceEntry"/>: a body for each range of bytes that
/// was accessed, and the lane sets of its <see cref="RaceSet"/>s.
/// </summary>
internal sealed class RaceExt
{
    private int[] _freeSets = new int[2];
    private int _freeCount;

    /// <summary>The bodies, the first <see cref="Count"/> of them in use.</summary>
    public RaceBody[] Bodies = new RaceBody[2];

    /// <summary>The number of bodies in use.</summary>
    public int Count;

    /// <summary>The lanes of each lane set as a mask.</summary>
    public uint[] SetMask = new uint[2];

    /// <summary>The clock of each lane of each lane set: set <c>s</c> and lane <c>l</c> at <c>s * 32 + l</c>.</summary>
    public uint[] SetClock = new uint[64];

    /// <summary>The site of each lane of each lane set, indexed like <see cref="SetClock"/>.</summary>
    public int[] SetSite = new int[64];

    /// <summary>The number of lane sets taken so far.</summary>
    public int SetCount;

    /// <summary>The approximate size in bytes of what the extension holds on to.</summary>
    public int Bytes =>
        (Bodies.Length * Unsafe.SizeOf<RaceBody>()) + (SetMask.Length * 4) + (SetClock.Length * 4) + (SetSite.Length * 4);

    /// <summary>Empties the extension for its next use.</summary>
    public void Reset()
    {
        Count = 0;
        SetCount = 0;
        _freeCount = 0;
    }

    /// <summary>Adds an empty body for the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    /// <returns>The index of the body.</returns>
    public int AddBody(int offset, int length)
    {
        if (Count == Bodies.Length)
        {
            Array.Resize(ref Bodies, Bodies.Length * 2);
        }

        Bodies[Count] = new RaceBody { Offset = offset, Length = length };
        return Count++;
    }

    /// <summary>Whether a body overlaps the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>).</summary>
    public bool HasBodyIn(int offset, int length)
    {
        for (var i = 0; i < Count; i++)
        {
            if (Bodies[i].Overlaps(offset, length))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Makes this extension what <paramref name="source"/> holds of the bytes [<paramref name="offset"/>, <paramref name="offset"/> + <paramref name="length"/>),
    /// counted from <paramref name="offset"/>: the bodies are cut to those bytes and the lane sets are copied as they are.
    /// </summary>
    public void CopyFrom(RaceExt source, int offset, int length)
    {
        Reset();
        SetMask = (uint[])source.SetMask.Clone();
        SetClock = (uint[])source.SetClock.Clone();
        SetSite = (int[])source.SetSite.Clone();
        SetCount = source.SetCount;
        _freeSets = (int[])source._freeSets.Clone();
        _freeCount = source._freeCount;
        for (var i = 0; i < source.Count; i++)
        {
            var body = source.Bodies[i];
            var low = Math.Max(body.Offset, offset);
            var high = Math.Min(body.Offset + body.Length, offset + length);
            if (low >= high)
            {
                continue;
            }

            body.Offset = low - offset;
            body.Length = high - low;
            if (Count == Bodies.Length)
            {
                Array.Resize(ref Bodies, Bodies.Length * 2);
            }

            Bodies[Count++] = body;
        }
    }

    /// <summary>Takes an empty lane set.</summary>
    /// <returns>The index of the set.</returns>
    public int NewSet()
    {
        int set;
        if (_freeCount > 0)
        {
            set = _freeSets[--_freeCount];
        }
        else
        {
            if (SetCount == SetMask.Length)
            {
                Array.Resize(ref SetMask, SetMask.Length * 2);
                Array.Resize(ref SetClock, SetClock.Length * 2);
                Array.Resize(ref SetSite, SetSite.Length * 2);
            }

            set = SetCount++;
        }

        SetMask[set] = 0;
        return set;
    }

    /// <summary>Gives a lane set back.</summary>
    /// <param name="set">The index of the set.</param>
    public void FreeSet(int set)
    {
        if (_freeCount == _freeSets.Length)
        {
            Array.Resize(ref _freeSets, _freeSets.Length * 2);
        }

        _freeSets[_freeCount++] = set;
    }
}
