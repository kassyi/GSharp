namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;/// <summary>
/// Transpiles a C# argument into equivalent CUDA C++ representation.
/// Specifically handles reference arguments (<c>ref</c>, <c>out</c>) by prefixing them with the address-of operator <c>&amp;</c>.
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class ArgumentTranspilerRule : SyntaxNodeTranspilerRuleBase<ArgumentSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="ArgumentTranspilerRule"/>.
    /// </summary>
    public ArgumentTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(ArgumentSyntax node, ref TranspileContext context)
    {
        if (node.RefKindKeyword.IsKind(SyntaxKind.RefKeyword, SyntaxKind.OutKeyword, SyntaxKind.InKeyword))
        {
            RefSyntaxHelper.TranspileAsByRefArgument(ref context, node.Expression);
        }
        else if (DeviceStringEmitter.IsDeviceFunctionStringArgument(node, context.Query.SemanticModel))
        {
            // A string exists on the device only as a view of constant code units, null or a parameter
            DeviceStringEmitter.AppendValue(node.Expression, ref context);
        }
        else
        {
            context.Visitor.Visit(node.Expression);
        }
    }
}
