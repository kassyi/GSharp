namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The first statement of the managed copy of a function that can call itself (<see cref="Analysis.RecursionCycles"/>):
/// <c>global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_ensure_stack("&lt;name&gt;", "&lt;place&gt;");</c>, which fails
/// with <see cref="InsufficientExecutionStackException"/> where C# would end the process with a stack overflow.
/// </summary>
internal static class ManagedStackCheck
{
    /// <summary>
    /// Adds the check to the start of <paramref name="method"/>, whose expression body becomes a block.
    /// <paramref name="memberName"/> is the name the user wrote.
    /// </summary>
    public static MethodDeclarationSyntax Add(MethodDeclarationSyntax method, string memberName, string place)
    {
        var check = Create(memberName, place);
        return method
            .WithExpressionBody(null)
            .WithSemicolonToken(default)
            .WithBody(WithCheck(check, method.Body, method.ExpressionBody, IsVoid(method.ReturnType)));
    }

    /// <summary>Adds the check to the start of <paramref name="function"/>, whose expression body becomes a block.</summary>
    public static LocalFunctionStatementSyntax Add(LocalFunctionStatementSyntax function, string memberName, string place)
    {
        var check = Create(memberName, place);
        return function
            .WithExpressionBody(null)
            .WithSemicolonToken(default)
            .WithBody(WithCheck(check, function.Body, function.ExpressionBody, IsVoid(function.ReturnType)));
    }

    private static bool IsVoid(TypeSyntax type) =>
        type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };

    // { <check> <statements> } or { <check> <expression>; } / { <check> return <expression>; }
    private static BlockSyntax WithCheck(StatementSyntax check, BlockSyntax? body, ArrowExpressionClauseSyntax? arrow,
        bool returnsVoid)
    {
        if (body is not null)
        {
            return body.WithStatements(body.Statements.Insert(0, check));
        }

        var expression = arrow?.Expression ??
                         throw new InvalidOperationException("A function that can call itself has no body.");
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax throwExpression => SyntaxFactory.ThrowStatement(throwExpression.Expression),
            _ when returnsVoid => SyntaxFactory.ExpressionStatement(expression),
            _ => SyntaxFactory.ReturnStatement(expression)
        };
        return SyntaxFactory.Block(check, statement);
    }

    // global::Kassyi.GSharp.Core.ManagedGpuContext.__gsharp_ensure_stack("<name>", "<place>");
    private static StatementSyntax Create(string memberName, string place)
    {
        var arguments = SyntaxFactory.SeparatedList(
        [
            SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(memberName))),
            SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(place)))
        ]);
        return SyntaxFactory.ExpressionStatement(
            SyntaxFactory.InvocationExpression(
                ManagedNames.CreateMemberAccess(GSharpInternalNames.Prelude.EnsureStack),
                SyntaxFactory.ArgumentList(arguments)
            )
        );
    }
}
