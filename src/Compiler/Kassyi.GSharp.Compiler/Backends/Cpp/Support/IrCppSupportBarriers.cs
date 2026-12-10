using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Compiler.Backends.Cpp.Support;

/// <summary>
/// The rows of the C++ writer for a block barrier on a route that spells it where it stands: the call alone as a
/// statement is spelled, a barrier anywhere else is not.
/// </summary>
internal static class IrCppSupportBarriers
{
    /// <summary>The shape of a barrier that is a statement of its own.</summary>
    public const string StackBarrier = "StackBarrier";

    /// <summary>The shape of a barrier that is not a statement of its own, which the route does not spell.</summary>
    public const string BarrierNotAStatement = "BarrierNotAStatement";

    /// <summary>
    /// Whether <paramref name="node"/> is a block barrier call on a route that spells it in place and, when it is,
    /// whether the C++ writer spells it; the children are counted on their own.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, CppBodyProfile profile, out IrSupport support)
    {
        support = default;
        if (profile.Splits != IrSplitPolicy.BlockBarrierInPlace ||
            node is not IrCall { Classification.Split: { IsSplit: true, Kind: IrSplitKind.BlockBarrier } } call)
        {
            return false;
        }

        support = parent is IrExpressionStatement && IrInPlaceBarrier.IsBare(call)
            ? IrSupport.Spelled(StackBarrier)
            : IrSupport.Unspelled(BarrierNotAStatement);
        return true;
    }
}
