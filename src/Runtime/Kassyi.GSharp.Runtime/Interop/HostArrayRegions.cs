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

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, Math.Max(4, _count * 2));
        }

        _entries[_count++] = (array, data);
    }

    /// <inheritdoc />
    public bool TryGetData(object array, out IntPtr data)
    {
        for (var i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_entries[i].Array, array))
            {
                data = _entries[i].Data;
                return true;
            }
        }

        data = IntPtr.Zero;
        return false;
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
