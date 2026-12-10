namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Which guards a failed check in the body of a lambda or local function disposes
/// (<see cref="LambdaTranspilerHelper"/>). C# disposes the <c>using</c> scopes around the call while the failure leaves
/// it, not those around the definition. The body is written where it is defined, so its guards in scope are the
/// definition's. They are the call's too when every call sits in the same <c>using</c> scopes, and then they are kept.
/// When the compiler sees every call and one of them is in other scopes, the definition's guards would be a wrong set
/// and the body disposes none of them. When something else may call the body (a delegate passed to a device function or
/// a library, stored, or made from a method group), the compiler cannot tell: the call then usually happens while the
/// expression that passes the delegate is evaluated, where the definition's guards are in scope, so they are kept.
/// </summary>
internal static class LambdaCallSites
{
    /// <summary>Whether the body of the lambda <paramref name="node"/> disposes the guards around its definition.</summary>
    public static bool KeepsDefinitionGuards(AnonymousFunctionExpressionSyntax node, SemanticModel model) =>
        !IsBound(node, model) ||
        node.Parent is not EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator } ||
        model.GetDeclaredSymbol(declarator) is not ILocalSymbol local ||
        KeepsDefinitionGuards(local, node, model);

    /// <summary>Whether the body of the local function <paramref name="node"/> disposes the guards around its definition.</summary>
    public static bool KeepsDefinitionGuards(LocalFunctionStatementSyntax node, SemanticModel model) =>
        !IsBound(node, model) ||
        model.GetDeclaredSymbol<IMethodSymbol>(node) is not { } method || KeepsDefinitionGuards(method, node, model);

    // A node of a lowered tree is not in the tree of the model, which cannot bind it
    private static bool IsBound(SyntaxNode node, SemanticModel model) => node.SyntaxTree == model.SyntaxTree;

    // True unless every use of the symbol is a call and one of them is in other using scopes than the definition
    private static bool KeepsDefinitionGuards(ISymbol symbol, SyntaxNode definition, SemanticModel model)
    {
        var scope = definition.Ancestors()
            .AsStackEnumerable()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault();
        if (scope is null)
        {
            return true;
        }

        var state = (symbol, model, depth: UsingDepth(definition));
        var allCalls = scope.DescendantNodes()
            .AsStackEnumerable()
            .All(state, static (node, s) => !IsUseOf(node, s.symbol, s.model) || IsCallTarget(node));
        return !allCalls || scope.DescendantNodes()
            .AsStackEnumerable()
            .All(state, static (node, s) => !IsUseOf(node, s.symbol, s.model) || UsingDepth(node) == s.depth);
    }

    private static bool IsUseOf(SyntaxNode node, ISymbol symbol, SemanticModel model) =>
        node is SimpleNameSyntax name &&
        name.Identifier.ValueText == symbol.Name &&
        SymbolEqualityComparer.Default.Equals(
            model.GetSymbolInfo(name).Symbol?.OriginalDefinition,
            symbol.OriginalDefinition);

    // f(...): the name is the expression that is called
    private static bool IsCallTarget(SyntaxNode name) =>
        name.Parent is InvocationExpressionSyntax invocation && invocation.Expression == name;

    // The using scopes around a node: the using statements whose body holds it, and the using declarations that come
    // before it in a block or switch section that holds it
    private static int UsingDepth(SyntaxNode node)
    {
        var depth = 0;
        var child = node;
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case UsingStatementSyntax usingStatement when usingStatement.Statement == child:
                    depth++;
                    break;
                case BlockSyntax block:
                    depth += CountUsingDeclarationsBefore(block.Statements, child);
                    break;
                case SwitchSectionSyntax section:
                    depth += CountUsingDeclarationsBefore(section.Statements, child);
                    break;
            }

            child = ancestor;
        }

        return depth;
    }

    private static int CountUsingDeclarationsBefore(SyntaxList<StatementSyntax> statements, SyntaxNode child)
    {
        var count = 0;
        foreach (var statement in statements)
        {
            if (statement == child)
            {
                break;
            }

            if (statement is LocalDeclarationStatementSyntax declaration && declaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword))
            {
                count++;
            }
        }

        return count;
    }
}
