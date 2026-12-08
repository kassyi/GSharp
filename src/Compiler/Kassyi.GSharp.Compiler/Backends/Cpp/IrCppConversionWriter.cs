using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Spells a conversion from the form of its decision: the operand alone where C# converts it implicitly and the
/// enclosing node decides any cast, a cast to the target type, a saturating Prelude call, or the folded value.
/// </summary>
internal static class IrCppConversionWriter
{
    /// <summary>Writes <paramref name="conversion"/>, without the parentheses of the source around it.</summary>
    /// <exception cref="InvalidOperationException">The conversion is one the writer does not spell.</exception>
    public static void Write(IrConversion conversion, in IrCppContext context)
    {
        var environment = context.Environment;
        var writer = environment.Writer;
        var decided = conversion.Decided;
        switch (decided.Form)
        {
            case IrConversionForm.Transparent:
                IrCppExpressionWriter.Write(conversion.Operand, in context);
                break;
            case IrConversionForm.Folded:
                var folded = decided.Folded ??
                    throw new InvalidOperationException("A folded conversion holds its constant.");
                writer.Append(ConstexprLiteral.FormatCppConstant(folded.Type, folded.Value));
                break;
            case IrConversionForm.FloatToInteger:
                WriteSaturating(conversion, decided, in context);
                break;
            case IrConversionForm.Cast:
                using (writer.Parentheses())
                {
                    environment.AppendType(conversion.Type);
                }

                IrCppExpressionWriter.Write(conversion.Operand, in context);
                break;
            default:
                throw new InvalidOperationException("A conversion the decision does not support is not spelled.");
        }
    }

    // [(<type>)]<helper>(<operand>): the helper gives an int, which a narrower target is cast back to
    private static void WriteSaturating(IrConversion conversion, IrConversionDecision decided, in IrCppContext context)
    {
        var environment = context.Environment;
        var writer = environment.Writer;
        if (decided.NeedsCast)
        {
            using (writer.Parentheses())
            {
                environment.AppendType(conversion.Type);
            }
        }

        var helper = decided.Helper ??
                     throw new InvalidOperationException("A saturating conversion holds its helper.");
        writer.Append(helper);
        using (writer.Parentheses())
        {
            IrCppExpressionWriter.WriteUnwrapped(conversion.Operand, in context);
        }
    }
}
