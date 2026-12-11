using System.ComponentModel;

namespace Kassyi.GSharp.Runtime.Interop;

/// <summary>
/// The arrays that one launch passed to the kernel, each with the address the kernel saw for its first element: the
/// device regions of a CUDA launch (<see cref="DeviceArrayRegions"/>), the pinned arrays and shadows of a CPU launch
/// (<see cref="HostArrayRegions"/>). The generated <c>Unmarshal_</c> methods and launchers read them through
/// <see cref="HeldArrayResolution"/> to turn an array the kernel assigned back into the array the caller passed.
/// </summary>
/// <remarks>
/// Every entry is recorded before the launch, keyed by the host array itself, so a lookup gives the array as the launch
/// passed it, whatever the kernel or an earlier write-back did to the fields that held it afterwards.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface ILaunchArrayRegions
{
    /// <summary>
    /// Gets the address the kernel saw for the first element of <paramref name="array"/>: <paramref name="preferred"/>
    /// when the launch passed the array at that address (the CPU gives each field that holds one converted array a
    /// shadow of its own), otherwise the first address the launch recorded for it.
    /// </summary>
    /// <param name="array">The host array, compared by reference.</param>
    /// <param name="preferred">The address a field holds after the launch.</param>
    /// <param name="data">The address, or <see cref="IntPtr.Zero"/>.</param>
    /// <returns>Whether the launch passed <paramref name="array"/>.</returns>
    bool TryGetData(object array, IntPtr preferred, out IntPtr data);

    /// <summary>
    /// Finds the <typeparamref name="T"/> array of the launch whose elements <paramref name="value"/> lies within.
    /// </summary>
    /// <param name="value">The array the kernel left, as the launch read it back.</param>
    /// <param name="elementSize">The size in bytes of one element in the memory the kernel read.</param>
    /// <param name="array">The array, or <see langword="null"/>.</param>
    /// <param name="offset">The element offset of <paramref name="value"/> in <paramref name="array"/>, or -1.</param>
    /// <typeparam name="T">The element type of the array.</typeparam>
    /// <returns>Whether such an array was found.</returns>
    bool TryFindArray<T>(GSharpArrayProxy value, int elementSize, [NotNullWhen(true)] out T[]? array, out int offset);

    /// <summary>
    /// Finds the <typeparamref name="T"/> array of the launch that <paramref name="value"/> covers whole: of the
    /// <typeparamref name="T"/> arrays with <paramref name="value"/>'s length that the launch passed at
    /// <paramref name="value"/>'s address, the first one recorded.
    /// </summary>
    /// <param name="value">The array the kernel left, as the launch read it back.</param>
    /// <param name="array">The array, or <see langword="null"/>.</param>
    /// <typeparam name="T">The element type of the array.</typeparam>
    /// <returns>Whether such an array was found.</returns>
    /// <remarks>
    /// A launch that reassigns many fields looks each one up by address, so the cost of the launch stays linear in its
    /// arrays as long as they lie at different addresses. Only arrays without elements can share one (two empty
    /// arrays on the CPU never do; CUDA gives them no region); a lookup that meets several arrays at its address
    /// visits them, so many of those at one address would make the launch quadratic again.
    /// </remarks>
    bool TryFindWhole<T>(GSharpArrayProxy value, [NotNullWhen(true)] out T[]? array);

    /// <summary>
    /// Records that the kernel assigned to <paramref name="field"/> an array that is none of the launch's, which the
    /// launcher reports after the launch's own error (<see cref="ThrowIfUnresolved"/>). The first one is kept.
    /// </summary>
    /// <param name="field">The field as the user wrote it (<c>Holder.Items</c>).</param>
    void MarkUnresolved(string field);

    /// <summary>Throws when a field could not be resolved (<see cref="MarkUnresolved"/>).</summary>
    /// <param name="kernel">The kernel as the user wrote it.</param>
    /// <exception cref="InvalidOperationException">A field could not be resolved.</exception>
    void ThrowIfUnresolved(string kernel);
}
