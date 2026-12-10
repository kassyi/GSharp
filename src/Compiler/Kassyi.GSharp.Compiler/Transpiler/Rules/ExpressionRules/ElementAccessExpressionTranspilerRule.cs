namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Transpiles array or pointer indexing and element access expressions into target dialect bracket notation (<c>expr[index]</c>).
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class ElementAccessExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<ElementAccessExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="ElementAccessExpressionTranspilerRule"/>.
    /// </summary>
    public ElementAccessExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        // An indexer of a struct is a call of its accessor function, whatever its number of arguments
        if (StructIndexerEmitter.TryTranspileAccess(node, ref context))
        {
            return;
        }

        if (node.ArgumentList.Arguments.Count > 1)
        {
            // C++17 reads a comma inside [] as the comma operator (#613)
            var reason = context.Query.SemanticModel.GetTypeSymbol(node.Expression) is IArrayTypeSymbol { Rank: > 1 }
                ? GpuCodeConstraints.MultidimensionalArray
                : GpuCodeConstraints.MultiArgumentIndexer;
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, reason);
            return;
        }

        // A string exists on the device only as a constant, null or a parameter; C# indexes it by UTF-16 code unit
        if (ConstantStringElement.TryAppend(node, ref context) ||
            DeviceStringEmitter.TryAppendElement(node, ref context))
        {
            return;
        }

        // An element of a null array throws NullReferenceException in C# (#706), after the index is evaluated
        if (ArrayNullCheckEmitter.TryAppendCheckedElement(node, ref context))
        {
            return;
        }

        context.Visitor.Visit(node.Expression);
        using (context.Emitter.Writer.Brackets())
        {
            if (node.ArgumentList.Arguments.Count > 0)
            {
                ArrayElementIndex.Append(node.ArgumentList.Arguments[0].Expression, ref context);
            }
        }
    }
}
