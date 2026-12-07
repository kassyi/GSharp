using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Analysis;

// Whether every lane of a warp runs a loop the same number of times: a uniform loop needs no iteration key
internal static class ActiveMaskLoopUniformity
{
    internal static bool IsUniformLoop(
        LoopCandidate loop,
        UniformityAnalysis? uniformity,
        SemanticModel semanticModel,
        bool unobservedIsVariant = false)
    {
        if (uniformity == null)
        {
            return false;
        }

        if (loop.StructuredLoop is CommonForEachStatementSyntax topForEach &&
            IsVariant(uniformity, topForEach.Expression, unobservedIsVariant))
        {
            return false;
        }

        foreach (var extentRoot in loop.GetExtentRoots())
        {
            if (extentRoot is StatementSyntax rootStatement &&
                ContainsNonUniformityInExtent(rootStatement, uniformity, semanticModel, unobservedIsVariant))
            {
                return false;
            }

            if (extentRoot is ExpressionSyntax rootExpression &&
                !RemovedCalls.IsRemovedCall(rootExpression, semanticModel))
            {
                if (((extentRoot.Parent is ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax &&
                      extentRoot == GetLoopCondition(extentRoot.Parent)) ||
                     (extentRoot.Parent is SwitchStatementSyntax switchParent &&
                      extentRoot == switchParent.Expression)) &&
                    IsVariant(uniformity, rootExpression, unobservedIsVariant))
                {
                    return false;
                }

                if (IsConditionOrSourceThreadVariant(rootExpression, uniformity, unobservedIsVariant) ||
                    IsMethodWithBodyCall(rootExpression, semanticModel) ||
                    ContainsNonUniformityInNode(rootExpression, uniformity, semanticModel, unobservedIsVariant))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static ExpressionSyntax? GetLoopCondition(SyntaxNode? loop) => loop switch
    {
        ForStatementSyntax f => f.Condition,
        WhileStatementSyntax w => w.Condition,
        DoStatementSyntax d => d.Condition,
        _ => null
    };

    internal static bool ContainsNonUniformityInExtent(
        StatementSyntax rootStatement,
        UniformityAnalysis uniformity,
        SemanticModel semanticModel,
        bool unobservedIsVariant = false)
    {
        if (IsConditionOrSourceThreadVariant(rootStatement, uniformity, unobservedIsVariant) ||
            IsMethodWithBodyCall(rootStatement, semanticModel))
        {
            return true;
        }

        return ContainsNonUniformityInNode(rootStatement, uniformity, semanticModel, unobservedIsVariant);
    }

    internal static bool ContainsNonUniformityInNode(
        SyntaxNode root,
        UniformityAnalysis uniformity,
        SemanticModel semanticModel,
        bool unobservedIsVariant = false)
    {
        foreach (var node in RemovedCalls.DescendantNodesThatRun(
                     root,
                     semanticModel,
                     static (n, model) => ActiveMaskIterationPlanner.IsNestedCallable(n) ||
                                          (n is InvocationExpressionSyntax inv && NameofOperator.Is(inv, model))))
        {
            if (IsConditionOrSourceThreadVariant(node, uniformity, unobservedIsVariant) ||
                IsMethodWithBodyCall(node, semanticModel))
            {
                return true;
            }
        }

        return false;
    }

    // A nested body asks with unobservedIsVariant: a node the analysis never saw then counts as thread-variant
    private static bool IsVariant(UniformityAnalysis uniformity, SyntaxNode expression, bool unobservedIsVariant) =>
        unobservedIsVariant ? uniformity.IsThreadVariantOrUnobserved(expression) : uniformity.IsThreadVariant(expression);

    internal static bool IsConditionOrSourceThreadVariant(
        SyntaxNode node,
        UniformityAnalysis uniformity,
        bool unobservedIsVariant = false) =>
        node switch
        {
            IfStatementSyntax ifStatement => IsVariant(uniformity, ifStatement.Condition, unobservedIsVariant),
            WhileStatementSyntax whileStatement => IsVariant(uniformity, whileStatement.Condition, unobservedIsVariant),
            DoStatementSyntax doStatement => IsVariant(uniformity, doStatement.Condition, unobservedIsVariant),
            ForStatementSyntax { Condition: { } condition } => IsVariant(uniformity, condition, unobservedIsVariant),
            CommonForEachStatementSyntax forEach => IsVariant(uniformity, forEach.Expression, unobservedIsVariant),
            SwitchStatementSyntax switchStatement => IsVariant(uniformity, switchStatement.Expression, unobservedIsVariant),
            SwitchExpressionSyntax switchExpression => IsVariant(uniformity, switchExpression.GoverningExpression, unobservedIsVariant),
            ConditionalExpressionSyntax conditional => IsVariant(uniformity, conditional.Condition, unobservedIsVariant),
            ConditionalAccessExpressionSyntax conditionalAccess => IsVariant(uniformity, conditionalAccess.Expression, unobservedIsVariant),
            BinaryExpressionSyntax binary when binary.IsKind(
                SyntaxKind.LogicalAndExpression,
                SyntaxKind.LogicalOrExpression,
                SyntaxKind.CoalesceExpression) => IsVariant(uniformity, binary.Left, unobservedIsVariant),
            AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression) =>
                IsVariant(uniformity, assignment.Left, unobservedIsVariant),
            IsPatternExpressionSyntax isPattern => IsVariant(uniformity, isPattern.Expression, unobservedIsVariant),
            CasePatternSwitchLabelSyntax { WhenClause: { } whenClause } =>
                IsVariant(uniformity, whenClause.Condition, unobservedIsVariant),
            SwitchExpressionArmSyntax { WhenClause: { } whenClause } =>
                IsVariant(uniformity, whenClause.Condition, unobservedIsVariant),
            _ => false
        };

    internal static bool IsMethodWithBodyCall(SyntaxNode node, SemanticModel semanticModel)
    {
        var compilation = semanticModel.Compilation;
        if (node is InvocationExpressionSyntax invocation)
        {
            if (NameofOperator.Is(invocation, semanticModel))
            {
                return false;
            }

            if (semanticModel.GetSymbol(invocation) is not IMethodSymbol callee)
            {
                return true;
            }

            if (HasCallableBody(callee, compilation))
            {
                return true;
            }
        }

        if (node is ExpressionSyntax expression && expression is not ParenthesizedExpressionSyntax)
        {
            if (NameofOperator.Encloses(expression, semanticModel))
            {
                return false;
            }

            var conversion = semanticModel.GetSafeConversion(expression);
            if (conversion is { IsUserDefined: true, MethodSymbol: { } convMethod } &&
                HasCallableBody(convMethod, compilation))
            {
                return true;
            }
        }

        if (node is UsingStatementSyntax usingStatement)
        {
            var typeNode = (SyntaxNode?)usingStatement.Declaration?.Type ?? usingStatement.Expression;
            if (typeNode != null && UsingHasDisposableBody(typeNode, semanticModel))
            {
                return true;
            }
        }

        if (node is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword } localUsing &&
            UsingHasDisposableBody(localUsing.Declaration.Type, semanticModel))
        {
            return true;
        }

        if (node is VariableDeclaratorSyntax
            {
                Parent.Parent: FixedStatementSyntax, Initializer.Value: { } fixedInit
            } &&
            PinnableReferenceLookup.Find(fixedInit, semanticModel) is { } pinnable &&
            HasCallableBody(pinnable.GetConstructedReducedFrom() ?? pinnable, compilation))
        {
            return true;
        }

        return semanticModel.GetSafeOperation(node) switch
        {
            IPropertyReferenceOperation { Property: var prop } =>
                (EmittedUserTypes.IsEmittedUserType(prop.ContainingType) &&
                 StructAbiMembers.HasAccessorFunctions(prop)) ||
                (prop.GetMethod is { } getter && HasCallableBody(getter, compilation)) ||
                (prop.SetMethod is { } setter && HasCallableBody(setter, compilation)),
            IObjectCreationOperation { Constructor: { IsImplicitlyDeclared: false } ctor } =>
                HasCallableBody(ctor, compilation),
            IBinaryOperation { OperatorMethod: { } opMethod } =>
                HasCallableBody(opMethod, compilation),
            IUnaryOperation { OperatorMethod: { } opMethod } =>
                HasCallableBody(opMethod, compilation),
            IIncrementOrDecrementOperation { OperatorMethod: { } opMethod } =>
                HasCallableBody(opMethod, compilation),
            ICompoundAssignmentOperation { OperatorMethod: { } opMethod } =>
                HasCallableBody(opMethod, compilation),
            IConversionOperation { OperatorMethod: { } opMethod } =>
                HasCallableBody(opMethod, compilation),
            _ => false
        };
    }

    internal static bool UsingHasDisposableBody(SyntaxNode typeOrExpression, SemanticModel semanticModel)
    {
        var type = semanticModel.GetTypeSymbol(typeOrExpression);
        return type is INamedTypeSymbol named &&
               EmittedUserTypes.IsEmittedUserType(named) &&
               UsingDisposeLookup.Find(named, semanticModel.Compilation) is { } dispose &&
               HasCallableBody(dispose, semanticModel.Compilation);
    }

    internal static bool HasCallableBody(IMethodSymbol callee, Compilation compilation)
    {
        if (callee.MethodKind is MethodKind.LocalFunction or MethodKind.DelegateInvoke or
            MethodKind.AnonymousFunction)
        {
            return true;
        }

        if (GpuMacroClassifier.Classify(callee).HasBody)
        {
            return true;
        }

        if (callee.HasAttribute(KnownAttributes.GpuDeviceFunction) ||
            DeviceExportTable.TryFind(callee, out _))
        {
            return true;
        }

        return DeviceFunctionBodies.TryGet(callee, compilation, out var bodies) && bodies.Length > 0;
    }
}
