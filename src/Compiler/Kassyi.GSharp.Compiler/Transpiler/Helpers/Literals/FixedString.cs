namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Literals;

/// <summary>
/// What the initializer of a <c>fixed (char* p = text)</c> declarator writes: the string the device holds, and the first
/// store through the pointer, which C# allows and the device cannot do.
/// </summary>
/// <param name="Source">The string expression that is pinned.</param>
/// <param name="Write">The first store through the pointer in the body of the statement, or <see langword="null"/>.</param>
internal readonly record struct FixedStringPlan(ExpressionSyntax Source, SyntaxNode? Write);

/// <summary>
/// <c>fixed (char* p = "abc")</c>: the pointer to the UTF-16 code units of a string, which C# ends with a zero. The
/// device holds a string as a view of constant <c>char16_t</c> units, whose literal ends with a zero as well, and a
/// null string is a view without data, so <c>p</c> is the data pointer of the view (<see cref="DeviceStringEmitter"/>).
/// </summary>
/// <remarks>
/// [WHY] The declarator was written as <c>char16_t* p = "abc"</c>, a narrow literal. A store through <c>p</c> changes
/// the interned string in C# and the read-only constant in C++ (undefined), so the store is reported (GSH0003) where
/// the statement itself writes it; a store through a pointer derived from <c>p</c> is not followed.
/// </remarks>
internal static class FixedString
{
    /// <summary>
    /// Decides what <paramref name="declarator"/> of a <c>fixed</c> statement writes when its initializer is a string;
    /// <see langword="null"/> for any other declarator.
    /// </summary>
    public static FixedStringPlan? Plan(VariableDeclaratorSyntax declarator, SemanticModel model)
    {
        if (declarator.Parent?.Parent is not FixedStatementSyntax fixedStatement ||
            declarator.Initializer?.Value is not { } source ||
            !GpuCodeConstraints.IsString(model.GetTypeSymbol(source)))
        {
            return null;
        }

        var local = model.GetDeclaredSymbol<ILocalSymbol>(declarator);
        return new FixedStringPlan(source, local is null ? null : FindWrite(fixedStatement.Statement, local, model));
    }

    /// <summary>
    /// Writes <c> = const_cast&lt;char16_t*&gt;(&lt;string&gt;.data)</c> for <paramref name="plan"/>, and reports the
    /// store that the plan found.
    /// </summary>
    public static void WriteInitializer(in FixedStringPlan plan, ref TranspileContext context)
    {
        if (plan.Write is { } write)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, write, GpuCodeConstraints.FixedStringWrite);
        }

        var writer = context.Emitter.Writer;
        writer.Append(" = const_cast<char16_t*>");
        using (writer.Parentheses())
        {
            // The view is a value: the pointer is read from a parenthesized copy of it
            using (writer.Parentheses())
            {
                DeviceStringEmitter.AppendValue(plan.Source, ref context);
            }

            writer.Append(".data");
        }
    }

    // The first assignment, compound assignment, increment or decrement of an element of the pointer (p[i], *p, *(p + i))
    private static SyntaxNode? FindWrite(StatementSyntax body, ILocalSymbol local, SemanticModel model)
    {
        foreach (var node in body.DescendantNodesAndSelf())
        {
            var target = node switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left,
                PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression) ||
                                                        prefix.IsKind(SyntaxKind.PreDecrementExpression) =>
                    prefix.Operand,
                PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) ||
                                                          postfix.IsKind(SyntaxKind.PostDecrementExpression) =>
                    postfix.Operand,
                _ => null
            };
            if (target is not null && IsElementOf(target, local, model))
            {
                return node;
            }
        }

        return null;
    }

    private static bool IsElementOf(ExpressionSyntax target, ILocalSymbol local, SemanticModel model)
    {
        target = target.UnwrapParentheses();
        return target switch
        {
            ElementAccessExpressionSyntax element => IsPointer(element.Expression, local, model),
            PrefixUnaryExpressionSyntax indirection when indirection.IsKind(SyntaxKind.PointerIndirectionExpression) =>
                IsPointer(indirection.Operand, local, model),
            _ => false
        };
    }

    // p, or p + n, p - n
    private static bool IsPointer(ExpressionSyntax expression, ILocalSymbol local, SemanticModel model)
    {
        expression = expression.UnwrapParentheses();
        return expression switch
        {
            IdentifierNameSyntax name => model.GetSymbol(name).IsEqualTo(local),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) ||
                                               binary.IsKind(SyntaxKind.SubtractExpression) =>
                IsPointer(binary.Left, local, model) || IsPointer(binary.Right, local, model),
            _ => false
        };
    }
}
