using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// Finds the array that a kernel assigned to its <c>ref</c> or <c>out</c> array parameter among the arrays of the
/// launch. The device cannot create an array for the caller, so the array it read back is one of the launch's arguments,
/// or a slice of one; the generated launcher compares its address with each of them and gives the caller that argument,
/// as C# would have assigned it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArrayReferenceMatch
{
    /// <summary>
    /// Gets the element offset of <paramref name="value"/> in an argument whose elements start at
    /// <paramref name="argumentData"/>, or -1 when <paramref name="value"/> does not lie within it.
    /// </summary>
    /// <param name="value">The array that the kernel left in the parameter, as the launch read it back.</param>
    /// <param name="argumentData">The address of the argument's first element, as the launch passed it.</param>
    /// <param name="argumentLength">The number of elements of the argument.</param>
    /// <param name="elementSize">The size in bytes of one element in the memory the kernel read.</param>
    /// <returns>The offset of <paramref name="value"/>'s first element, or -1.</returns>
    public static int OffsetIn(GSharpArrayProxy value, IntPtr argumentData, int argumentLength, int elementSize)
    {
        if (value.Data == IntPtr.Zero || argumentData == IntPtr.Zero || elementSize <= 0)
        {
            return -1;
        }

        var bytes = (long)value.Data - (long)argumentData;
        if (bytes < 0 || bytes % elementSize != 0)
        {
            return -1;
        }

        var offset = bytes / elementSize;
        return offset + value.Length <= argumentLength ? (int)offset : -1;
    }

    /// <summary>
    /// Throws when <paramref name="stream"/> is being captured into a CUDA graph: a launch that hands an assigned array
    /// back synchronizes to read it, and a captured copy would record the address of a buffer that ends with the
    /// launcher.
    /// </summary>
    /// <param name="stream">The stream of the launch.</param>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <param name="parameter">The parameter that the launcher reads back.</param>
    /// <exception cref="InvalidOperationException">The stream is being captured.</exception>
    public static void ThrowIfCapturing(IntPtr stream, string kernel, string parameter)
    {
        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var captureStatus));
        if (captureStatus != CUstreamCaptureStatus.None)
        {
            throw new InvalidOperationException(
                $"G#: kernel '{kernel}' cannot be launched on a stream that is being captured into a CUDA Graph: its " +
                $"ref/out parameter '{parameter}' is read back after the launch. End the capture first.");
        }
    }

    /// <summary>
    /// Creates the exception of a kernel that assigned to its <c>ref</c> or <c>out</c> array parameter an array that is
    /// none of the launch's arguments.
    /// </summary>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException NotAnArgument(string kernel, string parameter) =>
        new($"G#: kernel '{kernel}' assigned to its ref/out parameter '{parameter}' an array that is not one of the " +
            "launch's arguments; the device cannot create an array for the caller.");

    /// <summary>
    /// Creates the exception of a kernel that assigned to an array field of a struct argument an array that is none of
    /// the launch's arrays.
    /// </summary>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <param name="field">The field (<c>Holder.Items</c>).</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException FieldNotAnArgument(string kernel, string field) =>
        new($"G#: kernel '{kernel}' assigned to the field '{field}' of a struct argument an array that is not one of " +
            "the launch's arrays; the device cannot create an array for the caller.");

    /// <summary>
    /// Creates the exception of an <c>Unmarshal_</c> call without the launch's arrays whose array field holds, after the
    /// launch, an array of another length than before: the array the kernel assigned cannot be found without them.
    /// </summary>
    /// <param name="field">The field (<c>Holder.Items</c>).</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException FieldWithoutLaunchArrays(string field) =>
        new($"G#: the field '{field}' holds another array after the launch, and Unmarshal_ got no launch arrays to " +
            "find it among; pass the ILaunchArrayRegions of the launch.");

    /// <summary>
    /// Creates the exception of a <c>Launch{Kernel}Ptr</c> call that passed one proxy variable for two <c>ref</c> /
    /// <c>out</c> array parameters whose types differ: C# cannot pass one variable for both, so the kernel has no
    /// meaning for that call.
    /// </summary>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <param name="first">The first of the two parameters.</param>
    /// <param name="second">The second of the two parameters.</param>
    /// <returns>The exception to throw.</returns>
    public static ArgumentException OneProxyForTwoTypes(string kernel, string first, string second) =>
        new($"G#: kernel '{kernel}' got one proxy variable for its ref/out parameters '{first}' and '{second}', whose " +
            "types differ; C# cannot pass one variable for both. Pass a separate proxy for each.", second);
}
