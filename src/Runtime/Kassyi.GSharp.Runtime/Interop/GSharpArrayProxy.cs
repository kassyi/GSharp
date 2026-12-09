using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// A managed proxy struct representing the memory layout of the native GSharpArray&lt;T&gt; struct in CUDA.
/// Used for marshalling span/array arguments to explicit layout AOT context structs.
/// </summary>
/// <remarks>
/// A null array is <c>Data == 0</c>; an empty array has a non-null <see cref="Data"/> that is never dereferenced (the
/// pinned address of the empty array on the CPU), so the device tells the two apart as C# does (#706). A CUDA launch gives
/// each distinct empty array or view the address of its own that <see cref="EmptyArrayAddresses"/> hands out, the same
/// address to every holder of one object (arguments, struct fields, elements), so that the device compares them as C#
/// does and the launcher tells which of them a kernel assigned (<see cref="ArrayReferenceMatch"/>).
/// </remarks>
[StructLayout(LayoutKind.Explicit, Size = 16)]
public struct GSharpArrayProxy
{
    /// <summary>
    /// The base of the <see cref="Data"/> addresses of empty arrays on CUDA, and the address of an empty array that a
    /// <c>Marshal_</c> call without a launch table marshals: a non-null address that is never dereferenced, aligned for
    /// any element type. A launch gives its empty arrays the addresses above it (<see cref="EmptyArrayAddresses"/>).
    /// </summary>
    public const nint EmptyArrayData = 256;

    /// <summary>
    /// The distance between the <see cref="Data"/> addresses that a CUDA launch gives its distinct empty arrays: the k-th
    /// one (k from 1) has <see cref="EmptyArrayData"/> + k * <see cref="EmptyArrayDataStride"/> while that stays below
    /// <see cref="EmptyArrayDataLimit"/>. A multiple of 256, so that it keeps the alignment of <see cref="EmptyArrayData"/>.
    /// </summary>
    public const nint EmptyArrayDataStride = 256;

    /// <summary>
    /// The end of the range of addresses below which a launch gives its empty arrays an address without allocating
    /// anything. Windows maps nothing in the lowest 64 KiB; Linux maps nothing below <c>vm.mmap_min_addr</c>, which is 4096
    /// upstream, 32768 or 65536 on some distributions and architectures, and which an administrator may lower. The
    /// guarantee that G# relies on is that every address a kernel receives for a real region is a CUDA allocation under
    /// unified addressing, which lies far above this range, and that G# passes no memory that a user mapped inside it.
    /// Past this limit, a launch takes the addresses of its empty arrays from a chunk it allocates
    /// (<see cref="EmptyArrayAddresses"/>).
    /// </summary>
    public const nint EmptyArrayDataLimit = 65536;

    /// <summary>
    /// The <see cref="Data"/> that a launcher puts in the slot of an <c>out</c> array parameter before the launch: the
    /// kernel cannot read the parameter before it assigns it (C# definite assignment), so the value left in the slot
    /// says that it never did. Never dereferenced, never the address of an empty array (those start at
    /// <see cref="EmptyArrayData"/>), and never null.
    /// </summary>
    public const nint UnassignedArrayData = 128;

    [FieldOffset(0)]
    public IntPtr Data;

    [FieldOffset(8)]
    public int Length;

    /// <summary>
    /// Reserved: the 4 bytes after <see cref="Length"/> (<c>GSharpArray::flags</c> on the device), which the launchers
    /// write as 0 and the device does not read.
    /// </summary>
    [FieldOffset(12)]
    public int Flags;

    /// <summary>
    /// Rejects a proxy that describes no array: one with a negative <see cref="Length"/>, or with no
    /// <see cref="Data"/> and a length other than 0. Any other proxy is accepted as it is. For generated code only: the
    /// <c>Launch{Kernel}Ptr</c> launchers check each proxy argument with it.
    /// </summary>
    /// <param name="proxy">The proxy that the caller passed.</param>
    /// <param name="parameterName">The name of the launcher's parameter, for the exception.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="proxy"/> has a negative length.</exception>
    /// <exception cref="ArgumentException"><paramref name="proxy"/> has no data and a length other than 0.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ThrowIfInvalid(GSharpArrayProxy proxy, string parameterName)
    {
        if (proxy.Length < 0)
        {
            throw new ArgumentOutOfRangeException(
                parameterName, proxy.Length, "The array length must not be negative.");
        }

        if (proxy.Data == IntPtr.Zero && proxy.Length != 0)
        {
            throw new ArgumentException("A null array has no elements, so its length must be 0.", parameterName);
        }
    }

    /// <summary>
    /// Initializes a proxy for <paramref name="length"/> elements at <paramref name="data"/>; <see cref="Flags"/> is
    /// 0.
    /// </summary>
    /// <param name="data">The address of the first element, or <see cref="IntPtr.Zero"/> for a null array.</param>
    /// <param name="length">The number of elements the kernel sees as the array's <c>Length</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="data"/> is null and <paramref name="length"/> is not 0.</exception>
    public GSharpArrayProxy(IntPtr data, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (data == IntPtr.Zero && length != 0)
        {
            throw new ArgumentException("A null array has no elements, so its length must be 0.", nameof(length));
        }

        Data = data;
        Length = length;
        Flags = 0;
    }
}
