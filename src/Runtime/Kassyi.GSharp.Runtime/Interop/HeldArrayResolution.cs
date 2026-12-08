using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// Gives an array field of a struct the C# array that a kernel assigned to it: the device cannot create an array, so
/// the value it left is one of the arrays the launch passed (<see cref="ILaunchArrayRegions"/>), found by its address.
/// </summary>
/// <remarks>
/// The generated <c>Unmarshal_</c> of a <c>T[]</c> field copies the elements back into the array the field held before
/// the launch (<see cref="DataBefore"/>), then, when the field holds another array afterwards, assigns that array
/// (<see cref="Resolve{T}"/>). A value that matches no array of the launch is recorded and reported after the launch's
/// own error (<see cref="ILaunchArrayRegions.ThrowIfUnresolved"/>), and the field keeps its array.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class HeldArrayResolution
{
    /// <summary>
    /// Gets the address the launch gave the first element of <paramref name="array"/>, the array a field held before the
    /// launch: <see cref="IntPtr.Zero"/> for <see langword="null"/>. Without the launch's arrays (a caller of
    /// <c>Unmarshal_</c> that passes none), the address the field holds now when it still has the array's length, so
    /// that the field counts as unchanged, and <see cref="IntPtr.Zero"/> otherwise, so that no element is copied from
    /// an array of another length.
    /// </summary>
    /// <param name="regions">The arrays of the launch, or <see langword="null"/>.</param>
    /// <param name="array">The array the field held before the launch.</param>
    /// <param name="native">The array the kernel left in the field.</param>
    /// <returns>The address.</returns>
    public static IntPtr DataBefore(ILaunchArrayRegions? regions, object? array, GSharpArrayProxy native)
    {
        if (array is null)
        {
            return IntPtr.Zero;
        }

        if (regions is null)
        {
            return native.Length == ((Array)array).Length ? native.Data : IntPtr.Zero;
        }

        return regions.TryGetData(array, native.Data, out var data) ? data : native.Data;
    }

    /// <summary>
    /// Claims the copy of <paramref name="array"/>'s elements back to the host for one field: the launch copies each
    /// region (CUDA) or converted shadow (CPU) back once, whichever holder (argument or field) comes first, so that a
    /// second field that holds the same array does not copy and unmarshal its elements again.
    /// </summary>
    /// <param name="regions">The arrays of the launch, or <see langword="null"/>.</param>
    /// <param name="array">The array the field held before the launch.</param>
    /// <returns>Whether the caller copies the elements back.</returns>
    public static bool ClaimCopyBack(ILaunchArrayRegions? regions, object array) =>
        regions switch
        {
            DeviceArrayRegions device => device.TryClaimCopyBack(array),
            HostArrayRegions host => host.TryClaimCopyBack(array),
            _ => true
        };

    /// <summary>Whether the field that held <paramref name="array"/> holds another array afterwards.</summary>
    /// <param name="regions">The arrays of the launch, or <see langword="null"/>.</param>
    /// <param name="array">The array the field held before the launch.</param>
    /// <param name="native">The array the kernel left in the field.</param>
    /// <returns><see langword="true"/> when the address or the length differs from the one the launch passed.</returns>
    /// <remarks>
    /// On the CPU, an array the kernel reads in place is pinned until the launch ends, so a field that still holds it
    /// shows the array's own address, which is compared without a lookup.
    /// </remarks>
    public static bool IsReassigned(ILaunchArrayRegions? regions, Array? array, GSharpArrayProxy native) =>
        !(regions is HostArrayRegions && array is not null && native.Length == array.Length &&
          native.Data == DataAddress(array)) &&
        IsReassigned(DataBefore(regions, array, native), array, native);

    /// <summary>
    /// Whether the field that held <paramref name="array"/> at <paramref name="before"/> (<see cref="DataBefore"/>)
    /// holds another array afterwards.
    /// </summary>
    /// <param name="before">The address the kernel saw for the array before it ran.</param>
    /// <param name="array">The array the field held before the launch.</param>
    /// <param name="native">The array the kernel left in the field.</param>
    /// <returns><see langword="true"/> when the address or the length differs from the one the launch passed.</returns>
    public static bool IsReassigned(IntPtr before, Array? array, GSharpArrayProxy native) =>
        native.Data != before || native.Length != (array?.Length ?? 0);

    // The address of the first element of a pinned array, the one Marshal_ passes for an array read in place
    private static unsafe IntPtr DataAddress(Array array) =>
        (IntPtr)System.Runtime.CompilerServices.Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(array));

    /// <summary>
    /// Gets the C# array that the kernel assigned to a <c>T[]</c> field: <see langword="null"/>, or the array of the
    /// launch that <paramref name="value"/> covers whole.
    /// </summary>
    /// <param name="regions">The arrays of the launch, or <see langword="null"/> when the caller has none.</param>
    /// <param name="value">The array the kernel left in the field.</param>
    /// <param name="elementSize">The size in bytes of one element in the memory the kernel read.</param>
    /// <param name="current">The array the field held before the launch.</param>
    /// <param name="field">The field as the user wrote it, for the report.</param>
    /// <typeparam name="T">The element type of the field.</typeparam>
    /// <returns>The array to assign to the field.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="regions"/> is <see langword="null"/>: without the launch's arrays no array can be found.
    /// </exception>
    public static T[]? Resolve<T>(ILaunchArrayRegions? regions, GSharpArrayProxy value, int elementSize, T[]? current,
        string field)
    {
        if (value.Data == IntPtr.Zero)
        {
            return null;
        }

        if (regions is null)
        {
            throw ArrayReferenceMatch.FieldWithoutLaunchArrays(field);
        }

        // [WHY] A size of zero names no memory the kernel could have read, so no array of the launch is the value, as
        // TryFindArray (TryFindHeld) also answers
        if (elementSize > 0 && regions.TryFindWhole<T>(value, out var found))
        {
            return found;
        }

        // [WHY] CUDA gives every empty array one address that is never dereferenced, so an empty array the kernel
        // assigned names no array of the launch; it has no elements, so an empty array stands for it. The CPU pins every
        // empty array at an address of its own, so there a miss is a real one
        if (value.Length == 0 && regions is DeviceArrayRegions)
        {
            return current is { Length: 0 } ? current : [];
        }

        regions.MarkUnresolved(field);
        return current;
    }

    /// <summary>
    /// Finds the array of the launch that <paramref name="value"/>, which a kernel assigned to a <c>ref</c> or
    /// <c>out</c> array parameter, lies within, among the arrays that the struct arguments hold.
    /// </summary>
    /// <param name="regions">The arrays of the launch.</param>
    /// <param name="value">The array the kernel left in the parameter.</param>
    /// <param name="elementSize">The size in bytes of one element in the memory the kernel read.</param>
    /// <param name="array">The array, or <see langword="null"/>.</param>
    /// <param name="offset">The element offset of <paramref name="value"/> in <paramref name="array"/>, or -1.</param>
    /// <typeparam name="T">The element type.</typeparam>
    /// <returns>Whether such an array was found.</returns>
    public static bool TryFindHeld<T>(ILaunchArrayRegions? regions, GSharpArrayProxy value, int elementSize,
        [NotNullWhen(true)] out T[]? array, out int offset)
    {
        if (regions is not null)
        {
            return regions.TryFindArray(value, elementSize, out array, out offset);
        }

        array = null;
        offset = -1;
        return false;
    }
}
