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
    /// launch: <see cref="IntPtr.Zero"/> for <see langword="null"/>, <paramref name="native"/>'s address when the launch
    /// did not record the array (no table), so that the field counts as unchanged.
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

        return regions is not null && regions.TryGetData(array, out var data) ? data : native.Data;
    }

    /// <summary>Whether the field that held <paramref name="array"/> holds another array afterwards.</summary>
    /// <param name="regions">The arrays of the launch, or <see langword="null"/>.</param>
    /// <param name="array">The array the field held before the launch.</param>
    /// <param name="native">The array the kernel left in the field.</param>
    /// <returns><see langword="true"/> when the address or the length differs from the one the launch passed.</returns>
    public static bool IsReassigned(ILaunchArrayRegions? regions, Array? array, GSharpArrayProxy native) =>
        native.Data != DataBefore(regions, array, native) || native.Length != (array?.Length ?? 0);

    /// <summary>
    /// Gets the C# array that the kernel assigned to a <c>T[]</c> field: <see langword="null"/>, or the array of the
    /// launch that <paramref name="value"/> covers whole.
    /// </summary>
    /// <param name="regions">The arrays of the launch, or <see langword="null"/>, which keeps <paramref name="current"/>.</param>
    /// <param name="value">The array the kernel left in the field.</param>
    /// <param name="elementSize">The size in bytes of one element in the memory the kernel read.</param>
    /// <param name="current">The array the field held before the launch.</param>
    /// <param name="field">The field as the user wrote it, for the report.</param>
    /// <typeparam name="T">The element type of the field.</typeparam>
    /// <returns>The array to assign to the field.</returns>
    public static T[]? Resolve<T>(ILaunchArrayRegions? regions, GSharpArrayProxy value, int elementSize, T[]? current,
        string field)
    {
        if (value.Data == IntPtr.Zero)
        {
            return null;
        }

        if (regions is null)
        {
            return current;
        }

        if (regions.TryFindArray<T>(value, elementSize, out var found, out var offset) && offset == 0 &&
            found.Length == value.Length)
        {
            return found;
        }

        // [WHY] CUDA gives every empty array one address that is never dereferenced, so an empty array the kernel
        // assigned names no array of the launch; it has no elements, so an empty array stands for it
        if (value.Length == 0)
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
