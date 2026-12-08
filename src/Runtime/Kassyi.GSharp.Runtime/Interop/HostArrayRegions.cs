using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// The arrays that one CPU launch passed to the native kernel, each with the address the kernel saw: the pinned array,
/// or the pinned shadow of an array whose elements the launcher converts. The CPU counterpart of
/// <see cref="DeviceArrayRegions"/>.
/// </summary>
/// <remarks>
/// It is also the list of the <see cref="GCHandle"/>s that the generated <c>Marshal_</c> methods pin the arrays with
/// (their <c>allocatedPtrs</c>), which the launcher frees in its <c>finally</c> block; <c>Marshal_</c> records each array
/// it pins (<see cref="Record"/>), and the launcher records its own array arguments while they are pinned. Recording
/// only appends to an array: a launch holds few arrays, the field of a pinned array is checked against its own address
/// (<see cref="HeldArrayResolution.IsReassigned(ILaunchArrayRegions?, Array?, GSharpArrayProxy)"/>), and the lookups
/// by array and by address scan the entries, through an index built at the first lookup of a launch with many.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class HostArrayRegions : List<IntPtr>, ILaunchArrayRegions
{
    // [WHY] Up to this many entries a scan is cheaper than building an index
    internal const int ScanLimit = 8;

    private Entry[] _entries = [];
    private int _count;
    // The first entry of each array among the first _indexed entries, built only when a lookup meets many entries
    private Dictionary<object, int>? _firstEntry;
    private int _indexed;
    // The first and the last entry at each address among the first _addressed entries, and for each of those entries
    // the next one at its address (-1 for none), built only when a launch with many entries looks an address up
    private Dictionary<IntPtr, (int First, int Last)>? _atAddress;
    private int[] _nextAtAddress = [];
    private int _addressed;
    // The arrays claimed without an entry, created only when such a claim happens
    private HashSet<object>? _unrecordedClaims;
    private string? _unresolvedField;

    /// <summary>
    /// Records that the kernel sees the first element of <paramref name="array"/> at <paramref name="data"/>; a
    /// <see langword="null"/> array is not recorded.
    /// </summary>
    /// <param name="array">The host array.</param>
    /// <param name="data">The pinned address of its first element, or of the first element of its shadow.</param>
    public void Record(object? array, IntPtr data)
    {
        if (array is null)
        {
            return;
        }

        // [WHY] A claim made before the array had an entry stays made: this entry is then the array's first one, which
        // later claims answer from, and takes it over
        var claimed = _unrecordedClaims?.Remove(array) == true;
        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, Math.Max(4, _count * 2));
        }

        _entries[_count++] = new Entry(array, data) { Claimed = claimed };
    }

    /// <summary>
    /// Claims the copy of the elements of <paramref name="array"/>'s shadow back to the host, so that a converted array
    /// that several holders (arguments or fields) share is walked once: a second walk would read elements whose array
    /// fields the first walk already assigned.
    /// </summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <returns><see langword="true"/> for the first claim of <paramref name="array"/>; otherwise <see langword="false"/>.</returns>
    public bool TryClaimCopyBack(object array)
    {
        var first = FindFirst(array);
        if (first < 0)
        {
            // [WHY] Every array the launch passes is recorded, but a claim does not depend on that: an array without an
            // entry is still walked once
            _unrecordedClaims ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
            return _unrecordedClaims.Add(array);
        }

        ref var entry = ref _entries[first];
        if (entry.Claimed)
        {
            return false;
        }

        entry.Claimed = true;
        return true;
    }

    /// <inheritdoc />
    public bool TryGetData(object array, IntPtr preferred, out IntPtr data)
    {
        var first = FindFirst(array);
        if (first < 0)
        {
            data = IntPtr.Zero;
            return false;
        }

        // [WHY] A converted array that two holders pinned separately has two shadows; the one the kernel saw through
        // this holder is preferred
        data = _entries[first].Data;
        if (data != preferred && preferred != IntPtr.Zero)
        {
            for (var i = FindAt(preferred, -1); i >= 0; i = FindAt(preferred, i))
            {
                if (ReferenceEquals(_entries[i].Array, array))
                {
                    data = preferred;
                    break;
                }
            }
        }

        return true;
    }

    // The index of the first entry of array, or -1
    private int FindFirst(object array)
    {
        if (_count <= ScanLimit)
        {
            for (var i = 0; i < _count; i++)
            {
                if (ReferenceEquals(_entries[i].Array, array))
                {
                    return i;
                }
            }

            return -1;
        }

        _firstEntry ??= new Dictionary<object, int>(_count, ReferenceEqualityComparer.Instance);
        for (; _indexed < _count; _indexed++)
        {
            _firstEntry.TryAdd(_entries[_indexed].Array, _indexed);
        }

        return _firstEntry.TryGetValue(array, out var first) ? first : -1;
    }

    /// <inheritdoc />
    public bool TryFindArray<T>(GSharpArrayProxy value, int elementSize, [NotNullWhen(true)] out T[]? array,
        out int offset)
    {
        for (var i = 0; i < _count; i++)
        {
            if (_entries[i].Array is T[] candidate &&
                (offset = ArrayReferenceMatch.OffsetIn(value, _entries[i].Data, candidate.Length, elementSize)) >= 0)
            {
                array = candidate;
                return true;
            }
        }

        array = null;
        offset = -1;
        return false;
    }

    /// <inheritdoc />
    public bool TryFindWhole<T>(GSharpArrayProxy value, [NotNullWhen(true)] out T[]? array)
    {
        for (var i = FindAt(value.Data, -1); i >= 0; i = FindAt(value.Data, i))
        {
            if (_entries[i].Array is T[] candidate && candidate.Length == value.Length)
            {
                array = candidate;
                return true;
            }
        }

        array = null;
        return false;
    }

    // The index of the first entry after the entry at index after (-1: from the start) whose address is data, or -1
    private int FindAt(IntPtr data, int after)
    {
        if (_count <= ScanLimit)
        {
            for (var i = after + 1; i < _count; i++)
            {
                if (_entries[i].Data == data)
                {
                    return i;
                }
            }

            return -1;
        }

        var atAddress = IndexAddresses();
        if (after >= 0)
        {
            return _nextAtAddress[after];
        }

        return atAddress.TryGetValue(data, out var chain) ? chain.First : -1;
    }

    // Brings the index by address up to the entries recorded so far
    private Dictionary<IntPtr, (int First, int Last)> IndexAddresses()
    {
        var atAddress = _atAddress ??= new Dictionary<IntPtr, (int First, int Last)>(_count);
        if (_nextAtAddress.Length < _count)
        {
            Array.Resize(ref _nextAtAddress, _entries.Length);
        }

        for (; _addressed < _count; _addressed++)
        {
            _nextAtAddress[_addressed] = -1;
            ref var chain = ref CollectionsMarshal.GetValueRefOrAddDefault(atAddress, _entries[_addressed].Data,
                out var exists);
            if (exists)
            {
                _nextAtAddress[chain.Last] = _addressed;
            }
            else
            {
                chain.First = _addressed;
            }

            chain.Last = _addressed;
        }

        return atAddress;
    }

    /// <inheritdoc />
    public void MarkUnresolved(string field) => _unresolvedField ??= field;

    /// <inheritdoc />
    public void ThrowIfUnresolved(string kernel)
    {
        if (_unresolvedField is { } field)
        {
            throw ArrayReferenceMatch.FieldNotAnArgument(kernel, field);
        }
    }

    private struct Entry(object array, IntPtr data)
    {
        public readonly object Array = array;
        public readonly IntPtr Data = data;
        public bool Claimed;
    }
}
