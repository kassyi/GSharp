namespace Kassyi.GSharp.Core;

/// <summary>
/// Warp-level members that the intrinsic list (<c>src/NativeApi/ptx_intrinsics.yml</c>) cannot express: the overload
/// of <see cref="ActiveMask()"/> that takes a marker.
/// </summary>
public static partial class Warp
{
    /// <summary>
    /// Returns a 32-bit mask of the active threads of the calling warp, without narrowing it to the lanes of the same
    /// iteration of the enclosing loops.
    /// </summary>
    /// <param name="scope">What the call gives up: <see cref="ActiveMaskScope.AnyIteration"/>.</param>
    /// <returns>
    /// On the GPU, the result of <c>__activemask()</c>: it holds the calling lane and no lane that has exited, and
    /// inside a loop it may also hold lanes of other iterations of that loop. It costs no
    /// <c>__match_any_sync</c>. The CPU paths return the value of <see cref="ActiveMask()"/>.
    /// </returns>
    [CudaIntrinsic("__activemask")]
    public static uint ActiveMask(ActiveMaskScope scope) => ManagedGpuContext.ActiveMask();
}
