using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// A managed proxy struct representing the memory layout of the native GSharpArray&lt;T&gt; struct in CUDA.
/// Used for marshalling span/array arguments to explicit layout AOT context structs.
/// </summary>
/// <remarks>
/// A null array is <c>Data == 0</c>; an empty array has a non-null <see cref="Data"/> that is never dereferenced
/// (<see cref="EmptyArrayData"/> on CUDA, the pinned address of the empty array on the CPU), so the device tells the two
/// apart as C# does (#706). A CUDA launch of a kernel with a <c>ref</c> or <c>out</c> array parameter gives each empty
/// argument an address of its own (<see cref="EmptyArrayDataStride"/>), and keeps <see cref="EmptyArrayData"/> itself
/// for the empty arrays that a struct argument holds.
/// </remarks>
[StructLayout(LayoutKind.Explicit, Size = 16)]
public struct GSharpArrayProxy
{
    /// <summary>
    /// The <see cref="Data"/> of an empty array on CUDA: a non-null address that is never dereferenced, aligned for any
    /// element type, which no allocation returns (<c>cuMemAlloc</c> rejects zero bytes).
    /// </summary>
    public const nint EmptyArrayData = 256;

    /// <summary>
    /// The distance between the <see cref="Data"/> addresses that a CUDA launch of a kernel with a <c>ref</c> or
    /// <c>out</c> array parameter gives its empty arguments: the empty argument at parameter <c>n</c> has
    /// <see cref="EmptyArrayData"/> + (<c>n</c> + 1) * <see cref="EmptyArrayDataStride"/>, so that the launcher tells
    /// which of them the kernel assigned (<see cref="ArrayReferenceMatch"/>); <see cref="EmptyArrayData"/> itself is
    /// left to the empty arrays that a struct argument holds (the struct marshaling gives them that address and knows no
    /// parameter). A multiple of 256, so that it keeps the alignment of <see cref="EmptyArrayData"/>; the parameter space
    /// of a kernel (32,764 bytes, GSH0064) bounds the parameter count, so the addresses stay at most 256 * 32,765 bytes
    /// (about 8 MiB), where no allocation lies, and never reach <see cref="UnassignedArrayData"/>.
    /// </summary>
    public const nint EmptyArrayDataStride = 256;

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
