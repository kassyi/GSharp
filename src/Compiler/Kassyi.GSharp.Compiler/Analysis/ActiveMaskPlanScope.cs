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
    /// splices a lambda where it is created, so it reads a captured variable as the lambda's creation saw it; a local
    /// function may be called from such a lambda. A function that reads a variable of the method which the method
    /// writes anywhere (before or after the creation, inside the function itself, or in another function) can run with
    /// another value, and the analysis then answers too uniformly: the plan keys every loop instead. The same holds when
    /// any function around the body is of that kind. A write the rule cannot follow counts as a write.
    /// </summary>
    public bool IsUniformityTrusted(BlockSyntax nestedBody, SemanticModel semanticModel)
    {
        SyntaxNode? root = Declaration.Body ?? (SyntaxNode?)Declaration.ExpressionBody;
        if (root is null)
        {
            return true;
        }

        var writes = GetWrites(root, semanticModel);
        for (var node = nestedBody.Parent; node is not null && node != root; node = node.Parent)
        {
            if (node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            {
                continue;
            }

            foreach (var descendant in node.DescendantNodes())
            {
                if (descendant is not IdentifierNameSyntax captured)
                {
                    continue;
                }

                var variable = semanticModel.GetSymbolInfo(captured).Symbol;
                if (variable is not (ILocalSymbol or IParameterSymbol) ||
                    variable.DeclaringSyntaxReferences.IsDefaultOrEmpty ||
                    node.Span.Contains(variable.DeclaringSyntaxReferences[0].Span))
                {
                    continue;
                }

                if (writes.UnknownWrite || writes.WritesThroughRefLocal || writes.Symbols.Contains(variable))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private MethodWrites? _writes;

    private MethodWrites GetWrites(SyntaxNode root, SemanticModel semanticModel)
    {
        if (_writes is { } known)
        {
            return known;
        }

        var writes = new MethodWrites();
        foreach (var node in root.DescendantNodes())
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
                InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation
                    when MutatesReceiver(invocation, member, semanticModel) => member.Expression,
                _ => null
            };

            if (written != null)
            {
                CollectWritten(written, writes, semanticModel);
            }
        }

        _writes = writes;
        return writes;
    }

    // A call on a value type receiver that may change the receiver: an instance method that is not readonly, or an
    // extension method that takes the receiver by ref. A call the model cannot bind counts
    private static bool MutatesReceiver(
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax member,
        SemanticModel semanticModel)
    {
        if (semanticModel.GetTypeInfo(member.Expression).Type is { IsReferenceType: true })
        {
            return false;
        }

        if (semanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method)
        {
            return true;
        }

        if (method.IsExtensionMethod)
        {
            return (method.ReducedFrom ?? method).Parameters is [{ RefKind: RefKind.Ref }, ..];
        }

        return !method.IsStatic && !method.IsReadOnly && method.ContainingType is { IsReadOnly: false };
    }

    // The variable that a write to target changes. A write to an element or a field through a reference type leaves the
    // variable's own value; every other target the rule does not know counts as a write of an unknown variable
    private static void CollectWritten(ExpressionSyntax target, MethodWrites writes, SemanticModel semanticModel)
    {
        switch (target)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                CollectWritten(parenthesized.Expression, writes, semanticModel);
                break;
            case RefExpressionSyntax refExpression:
                CollectWritten(refExpression.Expression, writes, semanticModel);
                break;
            case ConditionalExpressionSyntax conditional:
                CollectWritten(conditional.WhenTrue, writes, semanticModel);
                CollectWritten(conditional.WhenFalse, writes, semanticModel);
                break;
            case TupleExpressionSyntax tuple:
                foreach (var argument in tuple.Arguments)
                {
                    CollectWritten(argument.Expression, writes, semanticModel);
                }

                break;
            case DeclarationExpressionSyntax declaration:
                CollectDesignation(declaration.Designation, writes, semanticModel);
                break;
            case IdentifierNameSyntax name:
                if (semanticModel.GetSymbolInfo(name).Symbol is { } symbol)
                {
                    writes.Symbols.Add(symbol);
                    writes.WritesThroughRefLocal |= symbol is ILocalSymbol { RefKind: not RefKind.None };
                }
                else
                {
                    writes.UnknownWrite = true;
                }

                break;
            case MemberAccessExpressionSyntax member:
                CollectThroughReceiver(member.Expression, writes, semanticModel);
                break;
            case ElementAccessExpressionSyntax element:
                CollectThroughReceiver(element.Expression, writes, semanticModel);
                break;
            default:
                writes.UnknownWrite = true;
                break;
        }
    }

    private static void CollectThroughReceiver(ExpressionSyntax receiver, MethodWrites writes, SemanticModel semanticModel)
    {
        switch (semanticModel.GetTypeInfo(receiver).Type)
        {
            case { IsReferenceType: true }:
                break;
            case { IsValueType: true }:
                CollectWritten(receiver, writes, semanticModel);
                break;
            default:
                writes.UnknownWrite = true;
                break;
        }
    }

    private static void CollectDesignation(VariableDesignationSyntax designation, MethodWrites writes, SemanticModel semanticModel)
    {
        switch (designation)
        {
            case SingleVariableDesignationSyntax single:
                if (semanticModel.GetDeclaredSymbol(single) is { } declared)
                {
                    writes.Symbols.Add(declared);
                }
                else
                {
                    writes.UnknownWrite = true;
                }

                break;
            case ParenthesizedVariableDesignationSyntax parenthesized:
                foreach (var variable in parenthesized.Variables)
                {
                    CollectDesignation(variable, writes, semanticModel);
                }

                break;
        }
    }

    private sealed class MethodWrites
    {
        public HashSet<ISymbol> Symbols { get; } = new(SymbolEqualityComparer.Default);

        public bool WritesThroughRefLocal { get; set; }

        public bool UnknownWrite { get; set; }
    }
}
