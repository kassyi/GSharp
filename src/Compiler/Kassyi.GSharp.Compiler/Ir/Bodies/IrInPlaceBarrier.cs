using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Ir.Bodies;

/// <summary>The form of a block barrier that a route spells where it stands: the call alone, with nothing to evaluate.</summary>
internal static class IrInPlaceBarrier
{
    /// <summary>Whether <paramref name="call"/> is a block barrier with no receiver, no argument and no parentheses.</summary>
    public static bool IsBare(IrCall call) =>
        call.Classification.Split.IsSplit &&
        call.Classification.Split.Kind == IrSplitKind.BlockBarrier &&
        call.Receiver is null &&
        call.Arguments.IsEmpty &&
        call.Parentheses == 0;
}
