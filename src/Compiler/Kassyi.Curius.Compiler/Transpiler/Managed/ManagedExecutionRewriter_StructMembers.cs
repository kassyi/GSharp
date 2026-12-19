namespace Kassyi.Curius.Compiler.Transpiler;

// Struct members (#1073): a member of a user struct that holds a construct only the managed path rewrites runs as a copy in
// the holder class of its struct (ManagedMemberRoutes). Two things belong to that: the body of the copy, which reads its
// struct through the reference it takes (SelfType), and the place that runs the member, a using, which
// calls the copy on a variable of its own
internal sealed partial class ManagedExecutionRewriter
{
    /// <summary>
    /// The struct whose member the body is a copy of, for the body of a copy in a holder class: <c>this</c> and the
    /// members read through it become the reference <c>__curius_copy_self</c>. <see langword="null"/> for any other body.
    /// </summary>
    public INamedTypeSymbol? SelfType { get; init; }

    private static IdentifierNameSyntax Self() => SyntaxFactory.IdentifierName(CuriusInternalNames.ManagedCopy.Self);

    public override SyntaxNode? VisitThisExpression(ThisExpressionSyntax node) =>
        SelfType is null ? base.VisitThisExpression(node) : Self().WithTriviaFrom(node);

    // The name of an instance member of the struct without a qualifier reads it through the implicit this:
    // __curius_copy_self.<name>, or the stub of a member that the holder cannot name
    private SyntaxNode? RewriteImplicitSelf(IdentifierNameSyntax node, SyntaxNode? rewritten)
    {
        if (SelfType is null ||
            rewritten is not SimpleNameSyntax name ||
            !ManagedMemberObstacles.IsImplicitSelfPosition(node) ||
            semanticModel.GetSymbol(node) is not { IsStatic: false } symbol ||
            !IsSelfMember(symbol))
        {
            return rewritten;
        }

        if (TryStubSelfMember(symbol, Self(), node) is { } stub)
        {
            return stub;
        }

        return SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            Self(),
            name.WithoutTrivia()
        ).WithTriviaFrom(node);
    }

    // x.<field> or this.<field> of a field that the holder cannot name, through its stub
    private SyntaxNode? TryRewriteSelfMemberAccess(MemberAccessExpressionSyntax node)
    {
        if (SelfType is null ||
            !node.IsKind(SyntaxKind.SimpleMemberAccessExpression) ||
            semanticModel.GetSymbol(node) is not { IsStatic: false } symbol ||
            !IsSelfMember(symbol) ||
            accessors.IsAccessible(symbol))
        {
            return null;
        }

        var receiver = Visit(node.Expression) as ExpressionSyntax ?? node.Expression;
        return TryStubSelfMember(symbol, receiver.WithoutTrivia(), node);
    }

    private bool IsSelfMember(ISymbol symbol) =>
        symbol is IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary } &&
        SymbolEqualityComparer.Default.Equals(symbol.ContainingType?.OriginalDefinition, SelfType?.OriginalDefinition);

    // The field, or the backing field of the auto-property, through the stub of the holder; null for a member that the
    // holder names
    private ExpressionSyntax? TryStubSelfMember(ISymbol symbol, ExpressionSyntax receiver, SyntaxNode node) =>
        symbol switch
        {
            IFieldSymbol field when !accessors.IsAccessible(field) =>
                accessors.SpellField(field, receiver).WithTriviaFrom(node),
            IPropertySymbol property when !accessors.IsAccessible(property) =>
                accessors.SpellBackingField(property, receiver).WithTriviaFrom(node),
            _ => null
        };

    // The copy of the Dispose that a using over a value of this type runs, or null when the user's Dispose runs
    private ManagedMemberRoute? GetDisposeRoute(ITypeSymbol? resource) =>
        ManagedMemberAnalysis.FindDispose(resource, semanticModel.Compilation) is { } dispose &&
        ManagedMemberRoutes.Of(dispose, semanticModel.Compilation) is { Form: ManagedRouteForm.StaticDispose } route
            ? route
            : null;

    // using (T x = e) S, using (e) S  ->  { T x = e; try S finally { <holder>.<copy>(ref x); } }
    // A resource declared with several variables is nested, the last one innermost, and disposed in the reverse order
    private SyntaxNode? TryLowerUsingStatement(UsingStatementSyntax original, UsingStatementSyntax visited)
    {
        if (!original.AwaitKeyword.IsKind(SyntaxKind.None))
        {
            return null;
        }

        var resource = original.Declaration is { } declared
            ? semanticModel.GetTypeSymbol(declared.Type)
            : original.Expression is { } expression ? semanticModel.GetTypeSymbol(expression) : null;
        if (GetDisposeRoute(resource) is not { } route)
        {
            return null;
        }

        StatementSyntax body = visited.Statement;
        if (visited.Declaration is { } declaration)
        {
            for (var i = declaration.Variables.Count - 1; i >= 0; i--)
            {
                body = ManagedUsingExpansion.Guard(declaration.Type, declaration.Variables[i], body, route);
            }

            return body.WithTriviaFrom(visited);
        }

        if (visited.Expression is not { } value || resource is null)
        {
            return null;
        }

        // The hidden variable of the C# specification, which holds the value that C# disposes
        var name = CuriusInternalNames.Using.ResourcePrefix + _nextUsingResourceId++;
        var declarator = SyntaxFactory.VariableDeclarator(name)
            .WithInitializer(SyntaxFactory.EqualsValueClause(value.WithoutTrivia()));
        return ManagedUsingExpansion.Guard(resource.ToCsharpTypeSyntax(), declarator, body, route).WithTriviaFrom(visited);
    }

    // { using var x = e; <rest> }  ->  { T x = e; try { <rest> } finally { <holder>.<copy>(ref x); } }
    // C# defines the declaration as the statement over the rest of its block, and the rest is the try
    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var visited = base.VisitBlock(node);
        if (visited is not BlockSyntax block)
        {
            return visited;
        }

        if (block.Statements.Count != node.Statements.Count)
        {
            // [WHY] The statements are paired with the original ones by position. A pass that adds or removes a statement
            // of the block breaks the pairing; leaving a routed using declaration as written would run the user's
            // Dispose, so the transpilation fails instead (CURI0048)
            foreach (var statement in node.Statements)
            {
                if (statement is LocalDeclarationStatementSyntax
                    {
                        UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword,
                        AwaitKeyword.RawKind: (int)SyntaxKind.None
                    } declaration &&
                    GetDisposeRoute(semanticModel.GetTypeSymbol(declaration.Declaration.Type)) is not null)
                {
                    throw new InvalidOperationException(
                        "A block with a using declaration whose Dispose has a managed copy changed its statement count.");
                }
            }

            return visited;
        }

        var statements = block.Statements;
        for (var i = statements.Count - 1; i >= 0; i--)
        {
            if (node.Statements[i] is not LocalDeclarationStatementSyntax
                {
                    UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword,
                    AwaitKeyword.RawKind: (int)SyntaxKind.None
                } original ||
                statements[i] is not LocalDeclarationStatementSyntax local ||
                GetDisposeRoute(semanticModel.GetTypeSymbol(original.Declaration.Type)) is not { } route)
            {
                continue;
            }

            var rest = ImmutableArray.CreateBuilder<StatementSyntax>(statements.Count - i - 1);
            for (var k = i + 1; k < statements.Count; k++)
            {
                rest.Add(statements[k]);
            }

            StatementSyntax guarded = SyntaxFactory.Block(rest);
            for (var k = local.Declaration.Variables.Count - 1; k >= 0; k--)
            {
                guarded = ManagedUsingExpansion.Guard(local.Declaration.Type, local.Declaration.Variables[k], guarded, route);
            }

            var kept = ImmutableArray.CreateBuilder<StatementSyntax>(i + 1);
            for (var k = 0; k < i; k++)
            {
                kept.Add(statements[k]);
            }

            kept.Add(guarded.WithLeadingTrivia(local.GetLeadingTrivia()));
            statements = SyntaxFactory.List(kept);
        }

        return block.WithStatements(statements);
    }
}
