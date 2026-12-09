using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>Spells a block barrier where it stands, as the call of the barrier of the native stack model.</summary>
internal static class IrCppBarrierWriter
{
    /// <summary>Writes the barrier call, without the <c>;</c> that the statement writer adds.</summary>
    /// <exception cref="InvalidOperationException">
    /// The route does not spell a barrier in place, or <paramref name="barrier"/> is not a bare call.
    /// </exception>
    public static void Write(IrCall barrier, in IrCppContext context)
    {
        if (context.Environment.Profile.Splits != IrSplitPolicy.BlockBarrierInPlace ||
            !IrInPlaceBarrier.IsBare(barrier))
        {
            throw new InvalidOperationException(
                "A block barrier is spelled in place only as a bare call on a route that spells it in place.");
        }

        context.Environment.Writer.Append(GSharpInternalNames.NativeStack.Barrier).Append('(').Append(')');
    }
}
