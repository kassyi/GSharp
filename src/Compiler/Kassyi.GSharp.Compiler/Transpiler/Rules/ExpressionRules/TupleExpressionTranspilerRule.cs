using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles a tuple literal (<c>(a, b + 1)</c>) into the brace initialization of the device <c>System_ValueTuple</c>
/// of its type: <c>System_ValueTuple&lt;int, int&gt;{a, b + 1}</c>.
/// </summary>
/// <remarks>
/// <para>
/// The elements are written left to right, converted to the type of the element where the literal converts them
/// (<c>(long, long) w = (a, 2)</c>); C++ evaluates the initializers of a brace initialization in order, as C# evaluates
/// the elements of a tuple literal (C# spec §12.8.6). The eighth element and the ones after it are the nested
/// <c>Rest</c> tuple. The left side of a deconstruction (<c>(a, b) = ...</c>) is not a value and is never visited
/// (<see cref="DeconstructionAssignment"/>).
/// </para>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class TupleExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<TupleExpressionSyntax>
{
    /// <summary>The GSH0003 text for a tuple literal that has no tuple type to take its elements from.</summary>
    public const string TupleWithoutType = "tuple literal without a tuple type (give it a type: (int, int) t = (a, b))";

    /// <inheritdoc />
    public override void Transpile(TupleExpressionSyntax node, ref TranspileContext context)
    {
        if (context.Query.SemanticModel.GetSafeOperation(node) is not ITupleOperation { Syntax: var syntax } tuple ||
            syntax.RawKind != node.RawKind ||
            (tuple.Type ?? tuple.NaturalType) is not INamedTypeSymbol { IsTupleType: true } type)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, TupleWithoutType);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        TupleValues.AppendLiteral(type, tuple.Elements, syntax, node, ref context);
    }
}
