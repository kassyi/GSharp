namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The method whose iteration plans are being built: the kernel or device function, and the uniformity analysis of its
/// body. The plan of the method body and the plan of each local function, lambda or other nested body in it share one
/// scope, so the flow graph is built once per method.
/// </summary>
internal sealed class ActiveMaskPlanScope(MethodDeclarationSyntax declaration, bool isDeviceFunction)
{
    private bool _uniformityCreated;
    private UniformityAnalysis? _uniformity;

    public MethodDeclarationSyntax Declaration { get; } = declaration;

    public bool IsDeviceFunction { get; } = isDeviceFunction;

    /// <summary>The uniformity analysis of the method body, built on first use; <see langword="null"/> when it does not bind.</summary>
    public UniformityAnalysis? GetUniformity(SemanticModel semanticModel)
    {
        if (!_uniformityCreated)
        {
            _uniformityCreated = true;
            var flowGraph = new MethodFlowGraph(semanticModel, Declaration);
            var masks = IsDeviceFunction ? new ArgumentMasks(ulong.MaxValue, 0) : default;
            _uniformity = flowGraph.TryGetUniformity(masks, out var uniformity) ? uniformity : null;
        }

        return _uniformity;
    }

    /// <summary>Whether <paramref name="block"/> is written in the tree of the method and inside its span.</summary>
    public bool Contains(BlockSyntax block) =>
        block.SyntaxTree == Declaration.SyntaxTree && Declaration.Span.Contains(block.Span);

    /// <summary>
    /// Whether the uniformity analysis of the method answers for the loops of <paramref name="nestedBody"/>. The analysis
    /// splices a lambda where it is created, so it reads a captured variable as the lambda's creation saw it. A lambda
    /// that reads a captured variable which the method writes outside the lambda (after the creation, before a call)
    /// can run with another value, and the analysis then answers too uniformly: the plan keys every loop instead.
    /// A local function is spliced where it is called and has no such gap.
    /// </summary>
    public bool IsUniformityTrusted(BlockSyntax nestedBody, SemanticModel semanticModel)
    {
        SyntaxNode? body = Declaration.Body ?? (SyntaxNode?)Declaration.ExpressionBody;
        if (nestedBody.Parent is not AnonymousFunctionExpressionSyntax lambda || body is null)
        {
            return true;
        }

        if (semanticModel.AnalyzeDataFlow(lambda) is not { Succeeded: true } flow)
        {
            return false;
        }

        var captured = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var symbol in flow.CapturedInside)
        {
            if (flow.ReadInside.Contains(symbol, SymbolEqualityComparer.Default))
            {
                captured.Add(symbol);
            }
        }

        if (captured.Count == 0)
        {
            return true;
        }

        // The lambda's own writes count too: a second call of the lambda reads what the first call wrote
        foreach (var node in body.DescendantNodes())
        {
            var written = node switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left,
                PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression) ||
                                                        prefix.IsKind(SyntaxKind.PreDecrementExpression) =>
                    prefix.Operand,
                PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) ||
                                                          postfix.IsKind(SyntaxKind.PostDecrementExpression) =>
                    postfix.Operand,
                ArgumentSyntax argument when argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) ||
                                             argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) =>
                    argument.Expression,
                _ => null
            };

            if (written != null && WritesCaptured(written, captured, semanticModel))
            {
                return false;
            }
        }

        return true;
    }

    // A write to the variable itself counts, so does a write to a field of a value type variable, or through a ref local
    // (which may alias it). A write to an element or to a field of a reference type leaves the variable's own value
    private static bool WritesCaptured(ExpressionSyntax target, HashSet<ISymbol> captured, SemanticModel semanticModel)
    {
        switch (target)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return WritesCaptured(parenthesized.Expression, captured, semanticModel);
            case TupleExpressionSyntax tuple:
                foreach (var argument in tuple.Arguments)
                {
                    if (WritesCaptured(argument.Expression, captured, semanticModel))
                    {
                        return true;
                    }
                }

                return false;
            case IdentifierNameSyntax name:
                return semanticModel.GetSymbolInfo(name).Symbol is { } symbol &&
                       (captured.Contains(symbol) || symbol is ILocalSymbol { RefKind: not RefKind.None });
            case MemberAccessExpressionSyntax member:
                return semanticModel.GetTypeInfo(member.Expression).Type is { IsValueType: true } &&
                       WritesCaptured(member.Expression, captured, semanticModel);
            default:
                return false;
        }
    }
}
