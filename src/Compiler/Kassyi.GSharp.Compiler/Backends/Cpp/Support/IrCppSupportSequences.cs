using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp.Support;

/// <summary>
/// The row of the C++ writer for the sequences the sequence pass makes: the lambda that declares the temporaries and
/// returns the value over them. The statements and the value are counted on their own.
/// </summary>
internal static class IrCppSupportSequences
{
    /// <summary>The shape of a sequence that holds a reference to a location among its temporaries.</summary>
    public const string ReferenceShape = "Reference";

    /// <summary>
    /// Whether <paramref name="node"/> is a sequence and, when it is, whether the C++ writer spells it on
    /// <paramref name="profile"/>.
    /// </summary>
    public static bool TryOf(IrNode node, IrNode? parent, CppBodyProfile profile, out IrSupport support)
    {
        if (node is not IrSequence sequence)
        {
            support = default;
            return false;
        }

        support = Of(sequence);
        return true;
    }

    // Only the sequence of a binary operator is spelled, the one the syntax route writes as the writer does: the
    // value is the operator, or a conversion of it, over the temporaries
    private static IrSupport Of(IrSequence sequence)
    {
        // The syntax route gives the lambda around a location the return type decltype(auto); the writer has no plan
        // of that return type
        if (sequence.Category is IrCategory.Location or IrCategory.ReadOnlyLocation)
        {
            return IrSupport.Unspelled("Location");
        }

        var value = sequence.Value;
        while (value is IrConversion conversion)
        {
            value = conversion.Operand;
        }

        return value switch
        {
            IrBinary => IrSupport.Spelled(HoldsReference(sequence) ? ReferenceShape : "Plain"),
            // The syntax route adds -> decltype(auto) after the parameter list of the lambda for a callee that returns
            // a reference, and binds a call tighter than a cast, which the writer neither plans nor spells
            IrCall or IrRuntimeCall => IrSupport.Unspelled("Call"),
            // The sites of the element store of an assignment are planned before its sequence begins, which
            // IrCppSequenceSites does not do
            IrAssignment or IrCompoundAssignment or IrIncrement => IrSupport.Unspelled("Store"),
            _ => IrSupport.Unspelled("Value")
        };
    }

    private static bool HoldsReference(IrSequence sequence)
    {
        foreach (var local in sequence.Locals)
        {
            if (local.RefKind != RefKind.None)
            {
                return true;
            }
        }

        return false;
    }
}
