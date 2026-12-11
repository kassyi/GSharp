namespace Kassyi.GSharp.Core;

/// <summary>
/// Names what a call of <see cref="Warp.ActiveMask(ActiveMaskScope)"/> gives up of the default contract of
/// <see cref="Warp.ActiveMask()"/>.
/// </summary>
/// <remarks>
/// The default <c>Warp.ActiveMask()</c> holds, inside a loop, only the lanes that are in the same iteration of every
/// enclosing loop, which costs one warp instruction (<c>__match_any_sync</c>) for each loop whose iteration it tells
/// apart. The overload that takes a scope
/// is the marker that turns that off: it is the plain <c>__activemask()</c> instruction.
/// </remarks>
public enum ActiveMaskScope
{
    /// <summary>
    /// The mask may hold lanes that are in another iteration of the enclosing loops, as the instruction
    /// <c>__activemask()</c> returns it. The CPU paths return the value of <see cref="Warp.ActiveMask()"/>.
    /// </summary>
    AnyIteration
}
