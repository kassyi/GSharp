namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Where a local function is written in the C++ of its block: C# lets a statement use a local function above its
/// declaration, and the C++ lambda must exist before that first use.
/// </summary>
/// <remarks>
/// The lambda is written in front of the first statement of its list that uses it, directly or through the local
/// functions that use it. A closure that copies a variable copies it at that point, so the capture analysis reads the
/// same position as the writer.
/// </remarks>
internal static class LocalFunctionWriteOrder
{
    /// <summary>
    /// The statement in front of which the C++ lambda of <paramref name="function"/> is written: the function itself,
    /// or the first statement of its list that uses it (also through another local function).
    /// </summary>
    /// <param name="function">A local function.</param>
    /// <param name="model">The semantic model of the tree of the function.</param>
    public static StatementSyntax WrittenBefore(LocalFunctionStatementSyntax function, SemanticModel model)
    {
        if (function.Parent is not { } owner || owner is not (BlockSyntax or SwitchSectionSyntax))
        {
            return function;
        }

        var statements = owner is BlockSyntax block ? block.Statements : ((SwitchSectionSyntax)owner).Statements;
        var index = statements.IndexOf(function);
        if (index < 0)
        {
            return function;
        }

        var isFunction = new bool[statements.Count];
        var uses = new int[statements.Count][];
        for (var i = 0; i < statements.Count; i++)
        {
            isFunction[i] = statements[i] is LocalFunctionStatementSyntax;
        }

        for (var s = 0; s < statements.Count; s++)
        {
            List<int> used = [];
            for (var f = 0; f < statements.Count; f++)
            {
                if (isFunction[f] && f != s && Uses(statements[s], (LocalFunctionStatementSyntax)statements[f], model))
                {
                    used.Add(f);
                }
            }

            uses[s] = [.. used];
        }

        return statements[FindPositions(isFunction, uses)[index]];
    }

    /// <summary>
    /// The index of the statement that each local function is written in front of: its own, or the first statement
    /// that uses it, directly or through the local functions that use it.
    /// </summary>
    /// <param name="isFunction">Whether each statement of the list is a local function.</param>
    /// <param name="uses">The indices of the local functions that each statement uses.</param>
    public static int[] FindPositions(bool[] isFunction, int[][] uses)
    {
        var count = isFunction.Length;
        var position = new int[count];
        for (var i = 0; i < count; i++)
        {
            position[i] = i;
        }

        for (var user = 0; user < count; user++)
        {
            foreach (var used in uses[user])
            {
                if (used != user && user < position[used])
                {
                    position[used] = user;
                }
            }
        }

        for (var changed = true; changed;)
        {
            changed = false;
            for (var function = 0; function < count; function++)
            {
                foreach (var used in uses[function])
                {
                    if (isFunction[function] && used != function && position[function] < position[used])
                    {
                        position[used] = position[function];
                        changed = true;
                    }
                }
            }
        }

        return position;
    }

    // The statement uses the local function: an identifier of its tree names it (same name and, when the model binds
    // it, the same symbol)
    private static bool Uses(StatementSyntax statement, LocalFunctionStatementSyntax function, SemanticModel model)
    {
        var symbol = model.GetDeclaredSymbol<ISymbol>(function);
        return statement
            .DescendantNodesAndSelf()
            .AsStackEnumerable()
            .OfType<IdentifierNameSyntax>()
            .Any((function, symbol, model), static (identifier, state) =>
                identifier.Identifier.ValueText == state.function.Identifier.ValueText &&
                (state.symbol == null || state.model.GetSymbol(identifier).IsEqualTo(state.symbol)));
    }
}
