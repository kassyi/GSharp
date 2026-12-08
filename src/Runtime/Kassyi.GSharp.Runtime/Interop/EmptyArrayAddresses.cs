using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// The device addresses that one CUDA launch gives its empty arrays and empty views: the same object always gets the same
/// address, and two different objects never do, so that the device compares them as C# does and the launcher tells which
/// of them a kernel assigned to a <c>ref</c> or <c>out</c> parameter (<see cref="ArrayReferenceMatch"/>).
/// </summary>
/// <remarks>
/// An empty array has no region (<c>cuMemAlloc</c> rejects zero bytes), so its <see cref="GSharpArrayProxy.Data"/> is an
/// address that is never dereferenced. The k-th distinct object of the launch (k from 1) gets
/// <see cref="GSharpArrayProxy.EmptyArrayData"/> + <see cref="GSharpArrayProxy.EmptyArrayDataStride"/> * k while that stays
/// below <see cref="GSharpArrayProxy.EmptyArrayDataLimit"/>, where the operating system maps nothing; past that the
/// addresses lie in chunks that the launch allocates and frees (<see cref="Free"/>), so that they stay unique for any
/// number of empty arrays. The table is created on the first empty array, so a launch without one allocates nothing.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class EmptyArrayAddresses
{
    // The bytes of one chunk of addresses past the null partition, and the addresses one chunk gives
    internal const int ChunkBytes = 64 * 1024;
    internal const int AddressesPerChunk = ChunkBytes / (int)GSharpArrayProxy.EmptyArrayDataStride;

    // The number of addresses below EmptyArrayDataLimit: k = 1 .. SyntheticAddresses
    internal const int SyntheticAddresses =
        (int)((GSharpArrayProxy.EmptyArrayDataLimit - GSharpArrayProxy.EmptyArrayData - 1) /
            GSharpArrayProxy.EmptyArrayDataStride);

    // The objects looked up by a linear scan before the dictionary takes over
    private const int LinearKeys = 8;

    // An offset that marks a whole array rather than a view into one
    private const int WholeArray = -1;

    // The chunks allocated and freed by every launch of the process, so that a test sees that a launch frees its chunks
    private static long s_chunksAllocated;
    private static long s_chunksFreed;

    private readonly Key[] _linear = new Key[LinearKeys];
    private Dictionary<Key, int>? _byKey;
    private List<IntPtr>? _chunks;
    private int _count;

    /// <summary>The number of distinct addresses given out so far.</summary>
    public int Count => _count;

    /// <summary>The number of chunks allocated for addresses past the null partition and not freed yet.</summary>
    public int ChunkCount => _chunks?.Count ?? 0;

    /// <summary>The number of chunks that every table of the process allocated, and the number it freed.</summary>
    internal static (long Allocated, long Freed) ChunkTotals =>
        (Interlocked.Read(ref s_chunksAllocated), Interlocked.Read(ref s_chunksFreed));

    /// <summary>Gets the address of the empty array <paramref name="array"/>: the same address for the same object.</summary>
    /// <param name="array">The empty array, compared by reference.</param>
    /// <param name="hStream">The stream of the launch, on which a chunk is allocated when one is needed.</param>
    /// <returns>A non-null address that is never dereferenced and that no other object of the launch has.</returns>
    public IntPtr AddressOf(object array, IntPtr hStream)
    {
        ArgumentNullException.ThrowIfNull(array);
        return AddressFor(new Key(array, WholeArray), hStream);
    }

    /// <summary>
    /// Gets the address of the empty view <paramref name="view"/>: the address of its array when that array is empty
    /// itself, otherwise one address per array and offset, as C# compares two views (<c>ArraySegment</c>, <c>Memory</c>).
    /// </summary>
    /// <param name="view">The empty view.</param>
    /// <param name="hStream">The stream of the launch.</param>
    /// <typeparam name="T">The element type.</typeparam>
    /// <returns>The address of the view.</returns>
    public IntPtr ViewAddressOf<T>(ReadOnlyMemory<T> view, IntPtr hStream)
    {
        if (MemoryMarshal.TryGetArray(view, out var segment) && segment.Array is { } array)
        {
            return array.Length == 0
                ? AddressOf(array, hStream)
                : AddressFor(new Key(array, segment.Offset), hStream);
        }

        // [WHY] A view over native memory compares by its manager and start, as Memory<T>.Equals does
        if (MemoryMarshal.TryGetMemoryManager<T, MemoryManager<T>>(view, out var manager, out var start, out _))
        {
            return AddressFor(new Key(manager, start), hStream);
        }

        return NewAddress(hStream);
    }

    /// <summary>
    /// Gets an address that no object of the launch has, for an empty value whose array cannot be named (a
    /// <c>Span&lt;T&gt;</c> argument).
    /// </summary>
    /// <param name="hStream">The stream of the launch.</param>
    /// <returns>A fresh address.</returns>
    public IntPtr NewAddress(IntPtr hStream)
    {
        _count++;
        return AddressAt(_count, hStream);
    }

    /// <summary>Frees the chunks on <paramref name="hStream"/> and forgets every address.</summary>
    /// <param name="hStream">The stream of the launch.</param>
    public void Free(IntPtr hStream)
    {
        if (_chunks is not null)
        {
            foreach (var chunk in _chunks)
            {
                // [WHY] Runs in the launcher's finally block: a failed free must not hide the launch's own exception
                if (CudaDriverApi.cuMemFreeAsync(chunk, hStream) == CUresult.CudaSuccess)
                {
                    Interlocked.Increment(ref s_chunksFreed);
                }
            }

            _chunks.Clear();
        }

        Array.Clear(_linear);
        _byKey?.Clear();
        _count = 0;
    }

    /// <summary>The address of the <paramref name="k"/>-th distinct object (from 1), without a chunk to place it in.</summary>
    /// <param name="k">The number of the object.</param>
    /// <returns>The address below <see cref="GSharpArrayProxy.EmptyArrayDataLimit"/>, or 0 when it lies past it.</returns>
    internal static IntPtr SyntheticAddressAt(int k) =>
        k <= SyntheticAddresses ? GSharpArrayProxy.EmptyArrayData + GSharpArrayProxy.EmptyArrayDataStride * k : 0;

    private IntPtr AddressFor(in Key key, IntPtr hStream)
    {
        var linear = Math.Min(_count, LinearKeys);
        for (var i = 0; i < linear; i++)
        {
            if (_linear[i].Equals(key))
            {
                return AddressAt(i + 1, hStream);
            }
        }

        if (_byKey is not null && _byKey.TryGetValue(key, out var found))
        {
            return AddressAt(found, hStream);
        }

        _count++;
        if (_count <= LinearKeys)
        {
            _linear[_count - 1] = key;
        }
        else
        {
            (_byKey ??= []).Add(key, _count);
        }

        return AddressAt(_count, hStream);
    }

    // The address of the k-th object: below the limit, or in chunk (k - SyntheticAddresses - 1) / AddressesPerChunk,
    // allocated when its first address is given out
    private IntPtr AddressAt(int k, IntPtr hStream)
    {
        if (k <= SyntheticAddresses)
        {
            return SyntheticAddressAt(k);
        }

        var past = k - SyntheticAddresses - 1;
        var chunk = past / AddressesPerChunk;
        _chunks ??= [];
        while (_chunks.Count <= chunk)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuMemAllocAsync(out var allocated, ChunkBytes, hStream));
            _chunks.Add(allocated);
            Interlocked.Increment(ref s_chunksAllocated);
        }

        return _chunks[chunk] + GSharpArrayProxy.EmptyArrayDataStride * (past % AddressesPerChunk);
    }

    // An array, or the manager of native memory, and the offset of a view into it (WholeArray for the array itself)
    private readonly struct Key(object owner, int offset) : IEquatable<Key>
    {
        private readonly object? _owner = owner;
        private readonly int _offset = offset;

        public bool Equals(Key other) => ReferenceEquals(_owner, other._owner) && _offset == other._offset;

        public override bool Equals(object? obj) => obj is Key other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_owner), _offset);
    }
}
