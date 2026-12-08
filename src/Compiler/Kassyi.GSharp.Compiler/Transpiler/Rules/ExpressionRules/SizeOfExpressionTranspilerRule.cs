namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles <c>sizeof(T)</c> of a built-in type, which C# defines as a constant, into the literal of its value
/// (<c>sizeof(int)</c> is <c>4</c>). Any other <c>sizeof</c> (a struct, <c>nint</c>) needs a layout that C# decides at
/// run time and is GSH0003.
/// </summary>
public sealed class SizeOfExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<SizeOfExpressionSyntax>
{
    /// <inheritdoc />
    public override void Transpile(SizeOfExpressionSyntax node, ref TranspileContext context)
    {
        // [WHY] An operand that stands alone reaches no rule that folds constants (a binary operand is folded with its
        // operator), so the value is written here
        if (context.Query.SemanticModel.GetSafeConstantValue(node) is { HasValue: true, Value: { } value } &&
            context.Query.SemanticModel.GetTypeSymbol(node) is { } type)
        {
            ConstantAtUseEmitter.Append(node, type, value, ref context);
            return;
        }

        context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, node.Kind().ToString());
        context.Visitor.AppendUnsupportedPlaceholder(node);
    }
}
