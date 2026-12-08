using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>Spells a conditional expression as <c>(cond?a:b)</c>, in parentheses of its own.</summary>
internal static class IrCppConditionalWriter
{
    /// <summary>Writes <paramref name="conditional"/>, without the parentheses of the source around it.</summary>
    /// <exception cref="InvalidOperationException">The conditional is a reference, which has no value form.</exception>
    public static void Write(IrConditional conditional, in IrCppContext context)
    {
        if (conditional.IsRef)
        {
            throw new InvalidOperationException("A ref conditional has no value form to spell.");
        }

        var writer = context.Environment.Writer;
        var decided = conditional.Decided;
        using (writer.Parentheses())
        {
            IrCppExpressionWriter.Write(conditional.Condition, in context);
            writer.Append('?');
            WriteBranch(conditional.WhenTrue, decided.ConvertsWhenTrue, decided.PromotedType, in context);
            writer.Append(':');
            WriteBranch(conditional.WhenFalse, decided.ConvertsWhenFalse, decided.PromotedType, in context);
        }
    }

    // The branch as it is, or converted to the type C# gives both branches where C++ would pick another type
    private static void WriteBranch(IrExpression branch, bool converts, ITypeSymbol? promotedType,
        in IrCppContext context)
    {
        if (promotedType is null)
        {
            IrCppExpressionWriter.Write(branch, in context);
            return;
        }

        IrCppOperand.Write(branch, converts, promotedType, in context);
    }
}
