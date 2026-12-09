using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// Finds the array that a kernel assigned to its <c>ref</c> or <c>out</c> array parameter among the arrays of the
/// launch. The device cannot create an array for the caller, so the array it read back is one of the launch's arguments,
/// or a slice of one; the generated launcher compares its address with each of them and gives the caller that argument,
/// as C# would have assigned it. When the kernel failed after it assigned the parameter, the launcher gives the caller
/// that argument before it throws the kernel's exception, as C#'s alias does.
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
        // [WHY] A length below 0 is no array: the slice that the launcher would make of it throws, which would replace the
        // error of a kernel that failed while it wrote the slot
        if (value.Data == IntPtr.Zero || argumentData == IntPtr.Zero || elementSize <= 0 || value.Length < 0)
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
    /// Gets the empty array that <paramref name="value"/> is the address of in <paramref name="table"/>: the array that a
    /// kernel took from a struct field, or from another argument, and assigned to a <c>ref</c> or <c>out</c> array
    /// parameter. No argument has its address, so <see cref="OffsetIn"/> finds none.
    /// </summary>
    /// <param name="table">The empty arrays of the launch, or <see langword="null"/> when it had none.</param>
    /// <param name="value">The array that the kernel left in the parameter, as the launch read it back.</param>
    /// <typeparam name="T">The element type of the parameter.</typeparam>
    /// <returns>The empty array, or <see langword="null"/> when <paramref name="value"/> is none of them.</returns>
    public static T[]? EmptyArrayAt<T>(EmptyArrayAddresses? table, GSharpArrayProxy value) =>
        value.Length == 0 && table?.OwnerAt(value.Data) is T[] array ? array : null;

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
    /// Creates the exception of a launch that ended without error although its kernel left an <c>out</c> array
    /// parameter unassigned (the slot still holds <see cref="GSharpArrayProxy.UnassignedArrayData"/>). C# requires every
    /// thread to assign an <c>out</c> parameter before it returns, so this is a defect of G#, not of the kernel.
    /// </summary>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException OutNotAssigned(string kernel, string parameter) =>
        new($"G#: internal error: kernel '{kernel}' returned without error, but its out parameter '{parameter}' was " +
            "never assigned. Please report it.");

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
