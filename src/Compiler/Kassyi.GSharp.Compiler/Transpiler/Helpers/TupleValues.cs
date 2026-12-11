using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the values of a tuple type: a tuple literal as the brace initialization of its <c>System_ValueTuple</c>, and
/// an element as C# converts it to the type of the element.
/// </summary>
internal static class TupleValues
{
    /// <summary>The number of elements that a <c>System_ValueTuple</c> holds before its <c>Rest</c>.</summary>
    public const int ItemsBeforeRest = 7;

    /// <summary>
    /// Writes <c>System_ValueTuple&lt;...&gt;{e1, ..., e7, {e8, ...}}</c> for the tuple type <paramref name="type"/> and
    /// the <paramref name="elements"/> of its literal (the operations after their implicit conversions).
    /// </summary>
    public static void AppendLiteral(INamedTypeSymbol type, ImmutableArray<IOperation> elements, SyntaxNode original,
        SyntaxNode lowered, ref TranspileContext context)
    {
        context.Emitter.Dialect.AppendType(ref context, type);
        AppendInitializer(type, elements, 0, original, lowered, ref context);
    }

    // {e1, ..., e7, {e8, ...}} from the element <first>
    private static void AppendInitializer(INamedTypeSymbol type, ImmutableArray<IOperation> elements, int first,
        SyntaxNode original, SyntaxNode lowered, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.Braces())
        {
            var last = Math.Min(first + ItemsBeforeRest, elements.Length);
            for (var i = first; i < last; i++)
            {
                writer.AppendIf(i > first, ", ");
                AppendElement(elements[i], type.TupleElements[i].Type, original, lowered, ref context);
            }

            if (elements.Length > first + ItemsBeforeRest)
            {
                writer.Append(", ");
                AppendInitializer(type, elements, first + ItemsBeforeRest, original, lowered, ref context);
            }
        }
    }

    /// <summary>
    /// Writes <paramref name="element"/> with the type <paramref name="type"/> that C# converts it to:
    /// <c>static_cast&lt;T&gt;(&lt;operand&gt;)</c> for an implicit conversion, the element as written otherwise.
    /// </summary>
    /// <remarks>
    /// <paramref name="original"/> is the expression the semantic model knows and <paramref name="lowered"/> the one that
    /// is written (<see cref="NullChecks.LoweredOperands"/>).
    /// </remarks>
    public static void AppendElement(IOperation element, ITypeSymbol type, SyntaxNode original, SyntaxNode lowered,
        ref TranspileContext context)
    {
        if (element is IConversionOperation { OperatorMethod: null, Conversion.IsIdentity: false } conversion &&
            conversion.Operand.Syntax is ExpressionSyntax conversionOperand &&
            NullChecks.LoweredOperands.Counterpart(conversionOperand, original, lowered) is { } operand &&
            !SymbolEqualityComparer.Default.Equals(conversion.Operand.Type, type))
        {
            var writer = context.Emitter.Writer;
            writer.Append("static_cast<");
            context.Emitter.Dialect.AppendType(ref context, type);
            writer.Append(">");
            using (writer.Parentheses())
            {
                context.Visitor.Visit(operand);
            }

            return;
        }

        if (element.Syntax is ExpressionSyntax elementSyntax &&
            NullChecks.LoweredOperands.Counterpart(elementSyntax, original, lowered) is { } syntax)
        {
            context.Visitor.Visit(syntax);
        }
    }
}
