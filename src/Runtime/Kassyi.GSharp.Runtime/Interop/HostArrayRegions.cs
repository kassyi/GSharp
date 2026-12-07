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
/// it pins (<see cref="Record"/>), and the launcher records its own array arguments while they are pinned. The entries
/// are kept in a list: a launch holds few arrays, and a lookup runs only after the kernel assigned an array.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class HostArrayRegions : List<IntPtr>, ILaunchArrayRegions
{
    private (object Array, IntPtr Data)[] _entries = [];
    private int _count;
    // The first address of each array, and whether it has more (a converted array held by two fields has two shadows)
    private Dictionary<object, (IntPtr First, bool Several)>? _byArray;
    private string? _unresolvedField;
    private HashSet<object>? _claimed;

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

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, Math.Max(4, _count * 2));
        }

        _entries[_count++] = (array, data);
        _byArray ??= new Dictionary<object, (IntPtr, bool)>(ReferenceEqualityComparer.Instance);
        ref var known = ref CollectionsMarshal.GetValueRefOrAddDefault(_byArray, array, out var exists);
        known = exists ? (known.First, known.First != data || known.Several) : (data, false);
    }

    /// <summary>
    /// Claims the copy of the elements of <paramref name="array"/>'s shadow back to the host, so that a converted array
    /// that several holders (arguments or fields) share is walked once: a second walk would read elements whose array
    /// fields the first walk already assigned.
    /// </summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <returns><see langword="true"/> for the first claim of the array; otherwise <see langword="false"/>.</returns>
    public bool TryClaimCopyBack(object array) =>
        (_claimed ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(array);

    /// <inheritdoc />
    public bool TryGetData(object array, IntPtr preferred, out IntPtr data)
    {
        if (_byArray is null || !_byArray.TryGetValue(array, out var known))
        {
            data = IntPtr.Zero;
            return false;
        }

        data = known.First;
        if (known.Several && data != preferred)
        {
            for (var i = 0; i < _count; i++)
            {
                if (ReferenceEquals(_entries[i].Array, array) && _entries[i].Data == preferred)
                {
                    data = preferred;
                    break;
                }
            }
        }

        return true;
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
    public void MarkUnresolved(string field) => _unresolvedField ??= field;

    /// <inheritdoc />
    public void ThrowIfUnresolved(string kernel)
    {
        if (_unresolvedField is { } field)
        {
            throw ArrayReferenceMatch.FieldNotAnArgument(kernel, field);
        }
    }
}
