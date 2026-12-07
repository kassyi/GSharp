namespace Kassyi.GSharp.Compiler.Analysis;

// Whether something other than the step of a for loop writes its counter: the proofs that read the counter as an
// iteration index or as a value the step cannot overflow hold only when nothing else does
internal static class LoopCounterWrites
{
    // A failed analysis counts as a write
    internal static bool WritesInside(DataFlowAnalysis? flow, ISymbol counter) =>
        flow is not { Succeeded: true } ||
        flow.WrittenInside.Contains(counter) ||
        flow.UnsafeAddressTaken.Contains(counter);

    // Anywhere in the method body: a ref, out or address of the counter (a ref local could write it in the loop body),
    // or a lambda or local function that writes it (a delegate made anywhere in the method may run in the loop body)
    internal static bool HasAliasOrCapturedWrite(SyntaxNode methodBody, SemanticModel model, ISymbol counter) =>
        methodBody.DescendantNodes()
            .AsStackEnumerable()
            .Any((model, counter), static (node, state) =>
                TakesReference(node, state.model, state.counter) ||
                WritesCaptured(node, state.model, state.counter));

    // A lambda or local function that writes the counter; one that only reads it does not matter
    private static bool WritesCaptured(SyntaxNode node, SemanticModel model, ISymbol counter)
    {
        var body = node switch
        {
            AnonymousFunctionExpressionSyntax lambda => lambda.Body,
            LocalFunctionStatementSyntax { Body: { } block } => block,
            LocalFunctionStatementSyntax { ExpressionBody.Expression: { } expression } => expression,
            _ => null
        };
        return body != null && WritesInside(model.AnalyzeDataFlow(body), counter);
    }

    // ref i, out i, ref i as a ref local initializer, &i; ref (i) and &(i) name the counter as well
    private static bool TakesReference(SyntaxNode node, SemanticModel model, ISymbol counter)
    {
        var expression = node switch
        {
            ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
                argument.Expression,
            RefExpressionSyntax reference => reference.Expression,
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } address => address.Operand,
            _ => null
        };
        return expression != null &&
               expression.UnwrapParentheses() is IdentifierNameSyntax identifier &&
               SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(identifier).Symbol, counter);
    }
}
