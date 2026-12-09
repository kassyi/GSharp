namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Whether the local that keeps a closure is used only while the variable that the closure captures is alive, so that
/// the closure can refer to the C++ variable.
/// </summary>
/// <remarks>
/// A closure that is kept in a local declared outside the scope of a captured variable outlives the C++ variable only
/// when something can call it after that scope ended. The form that cannot: a statement of the block that is one
/// instance of the variable stores the closure, and every other use of the holder is a call, or a store of another
/// value, in a statement of that block after it. Each run of the block stores the closure before it calls it (the block
/// has no label and no <c>goto case</c> that could skip the store), so a call never reaches the closure of a run that
/// ended, and it sees the variable as C# does.
/// </remarks>
internal static class KeptHolderUse
{
    /// <summary>
    /// Whether every use of <paramref name="holder"/> in <paramref name="root"/> is the store <paramref name="store"/>,
    /// a store of another value or a call, and the other uses are in the block <paramref name="instance"/> after the
    /// statement of the store.
    /// </summary>
    /// <param name="holder">The local that keeps the closure.</param>
    /// <param name="store">The assignment that stores the closure.</param>
    /// <param name="instance">The node whose end ends one instance of the captured variable.</param>
    /// <param name="root">The body of the member.</param>
    /// <param name="model">The semantic model of the tree of the body.</param>
    public static bool IsCalledOnlyWhileAlive(
        ISymbol? holder, SyntaxNode store, SyntaxNode? instance, SyntaxNode root, SemanticModel model)
    {
        if (holder is not ILocalSymbol { IsRef: false, Type.TypeKind: TypeKind.Delegate } ||
            instance is not BlockSyntax block ||
            FindStatement(store) is not { } storeStatement ||
            storeStatement.Parent != block ||
            HasJump(block))
        {
            return false;
        }

        foreach (var node in root.DescendantNodes())
        {
            if (node is IdentifierNameSyntax name &&
                name.Identifier.ValueText == holder.Name &&
                model.GetSymbol(name).IsEqualTo(holder) &&
                !IsAllowedUse(name, store, storeStatement, block))
            {
                return false;
            }
        }

        return true;
    }

    private static StatementSyntax? FindStatement(SyntaxNode node) =>
        node.AncestorsAndSelf().AsStackEnumerable().FirstOrDefault(static a => a is StatementSyntax) as StatementSyntax;

    // The store itself, or a store of another value or a call in the block after the store, and not in a function that
    // could be kept
    private static bool IsAllowedUse(
        IdentifierNameSyntax name, SyntaxNode store, StatementSyntax storeStatement, BlockSyntax block)
    {
        if (name.Ancestors().AsStackEnumerable().Any(LambdaCaptureEscapes.IsFunction))
        {
            return false;
        }

        var isStore = name.Parent is AssignmentExpressionSyntax
        {
            RawKind: (int)SyntaxKind.SimpleAssignmentExpression
        } assignment && assignment.Left == name;
        if (isStore && name.Parent == store)
        {
            return true;
        }

        var isCall = name.Parent is InvocationExpressionSyntax call && call.Expression == name;
        return (isStore || isCall) && block.Span.Contains(name.Span) && name.SpanStart >= storeStatement.Span.End;
    }

    // A label or a goto in the block can run a statement again, or skip the store
    private static bool HasJump(SyntaxNode block)
    {
        foreach (var node in block.DescendantNodes(static n => !LambdaCaptureEscapes.IsFunction(n)))
        {
            if (node is LabeledStatementSyntax or GotoStatementSyntax)
            {
                return true;
            }
        }

        return false;
    }
}
