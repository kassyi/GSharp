using System.Runtime.ExceptionServices;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Releases a group of device numbers so that one failed release does not leave the others allocated until the
/// workspace is disposed.
/// </summary>
internal static class GpuBigUIntRelease
{
    /// <summary>
    /// Disposes <paramref name="number"/> and collects what the release throws instead of letting it stop the release of
    /// the numbers after it.
    /// </summary>
    /// <typeparam name="T">The number type (<see cref="GpuBigUInt"/>).</typeparam>
    /// <param name="number">The number to release.</param>
    /// <param name="errors">The failures so far; created by the first one.</param>
    public static void Release<T>(T number, ref List<Exception>? errors)
        where T : struct, IDisposable
    {
        try
        {
            number.Dispose();
        }
        catch (Exception ex)
        {
            (errors ??= []).Add(ex);
        }
    }

    /// <summary>
    /// <see cref="Release{T}"/> for a number that may never have been allocated: a null one is skipped.
    /// </summary>
    /// <typeparam name="T">The number type (<see cref="GpuBigUInt"/>).</typeparam>
    /// <param name="number">The number to release, or null.</param>
    /// <param name="errors">The failures so far; created by the first one.</param>
    public static void ReleaseIfAllocated<T>(T? number, ref List<Exception>? errors)
        where T : struct, IDisposable
    {
        if (number is { } allocated)
        {
            Release(allocated, ref errors);
        }
    }

    /// <summary>
    /// After the cleanup of a failed allocation: throws nothing when every release succeeded (the caller then rethrows
    /// <paramref name="original"/> with <c>throw;</c>), otherwise the original exception first and the release failures
    /// after it, together in an <see cref="AggregateException"/>.
    /// </summary>
    /// <param name="original">The exception that stopped the allocation.</param>
    /// <param name="releaseErrors">The result of <see cref="Release{T}"/>.</param>
    public static void ThrowIfReleaseFailed(Exception original, List<Exception>? releaseErrors)
    {
        if (releaseErrors is null)
        {
            return;
        }

        releaseErrors.Insert(0, original);
        throw new AggregateException(
            "Allocating device numbers failed and releasing the ones already allocated failed too.", releaseErrors);
    }

    /// <summary>
    /// After a release that nothing else failed: throws nothing for no error, a single error as it is, several errors
    /// together in an <see cref="AggregateException"/>.
    /// </summary>
    /// <param name="releaseErrors">The result of <see cref="Release{T}"/>.</param>
    public static void ThrowReleaseErrors(List<Exception>? releaseErrors)
    {
        if (releaseErrors is null)
        {
            return;
        }

        if (releaseErrors.Count == 1)
        {
            ExceptionDispatchInfo.Capture(releaseErrors[0]).Throw();
        }

        throw new AggregateException("Releasing device numbers failed.", releaseErrors);
    }
}
