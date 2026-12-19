namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The managed copy of a null-conditional access that calls an extension method on one of its bindings
/// (<c>q?[i].M()</c>, <c>h?.Inner.M()</c>, <c>s?.M()</c>): the receiver goes into a pattern variable, and the access
/// is written on it, with the call as the static call of the method that the semantic model chose.
/// </summary>
/// <remarks>
/// [WHY] <see cref="ManagedNameQualifier"/> writes an extension call as the static call with its receiver as the first
/// argument, because the generated file has none of the user's <c>using</c> directives. Inside <c>WhenNotNull</c> the
/// receiver is a binding (<c>[i]</c>, <c>.Inner</c>), which cannot stand alone; importing the class into the generated
/// file instead would let C# resolve the call again in another scope and pick another method (or none). The access
/// becomes <c>(r is { } t ? (R)(M(t[i])) : default(R))</c>, or <c>if (r is { } t) { M(ref t[i]); }</c> as a statement:
/// the receiver is evaluated once, the rest only when it is not null, as C# does.
/// </remarks>
internal static class ManagedConditionalAccess
{
    /// <summary>
    /// A placeholder for the receiver itself as the first argument of a static call (<c>s?.M()</c>), replaced by the
    /// pattern variable (<see cref="ConditionalAccess.ReceiverPlaceholder"/>).
    /// </summary>
    public static ExpressionSyntax CreateReceiverMarker() =>
        SyntaxFactory.IdentifierName(CuriusInternalNames.Lowering.ConditionalReceiverPrefix).WithAdditionalAnnotations(
            ConditionalAccess.ReceiverPlaceholder);

    /// <summary>
    /// The type of the value of the receiver of the null-conditional access that holds <paramref name="node"/>: the
    /// receiver's type, or <c>T</c> of a <c>Nullable&lt;T&gt;</c>, which is the type of the pattern variable.
    /// </summary>
    public static ITypeSymbol? GetValueType(SyntaxNode node, SemanticModel semanticModel) =>
        FindOwner(node) is { } access && semanticModel.GetTypeSymbol(access.Expression) is { } type
            ? type is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var value]
            }
                ? value
                : type
            : null;

    /// <summary>
    /// Whether the managed copy of <paramref name="node"/> needs the pattern variable: its <c>WhenNotNull</c> (not
    /// that of an access nested in it) calls an extension method on a binding of <paramref name="node"/>, uses a
    /// property or an indexer of a generic struct that declares <c>SharedMemory&lt;T&gt;</c> on one
    /// (<see cref="ManagedTypeKeyedMembers"/>, whose type-key scope wraps the use), or holds an access that needs one,
    /// whose receiver starts with a binding of <paramref name="node"/>.
    /// </summary>
    public static bool NeedsReceiverVariable(ConditionalAccessExpressionSyntax node, SemanticModel semanticModel) =>
        node.WhenNotNull
            .DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any((Access: node, Model: semanticModel), static (n, state) =>
                n switch
                {
                    InvocationExpressionSyntax call =>
                        IsCallOnBinding(call) &&
                        FindOwner(call) == state.Access &&
                        state.Model.GetSymbol(call) is IMethodSymbol { ReducedFrom: not null },
                    ConditionalAccessExpressionSyntax nested =>
                        FindOwner(nested) == state.Access && NeedsReceiverVariable(nested, state.Model),
                    ExpressionSyntax use => IsTypeKeyedUseOnBinding(use, state.Access, state.Model) ||
                                            IsWrappedLocationOnBinding(use, state.Access, state.Model),
                    _ => false
                });

    // ?.Cell, ?[i].Cell or ?.Inner.Cell = v with a member of a generic struct that declares SharedMemory<T>: the use
    // enters the type-key scope of its closed struct through a call that wraps it (ManagedTypeKeyedMembers), and a
    // binding cannot stand in that call outside its access, so the use is written on the variable
    private static bool IsTypeKeyedUseOnBinding(ExpressionSyntax use, ConditionalAccessExpressionSyntax access,
        SemanticModel semanticModel) =>
        ManagedTypeKeyedMembers.GetAccessTarget(use) is { } target &&
        StartsWithBinding(target) &&
        FindOwner(target) == access &&
        ManagedTypeKeyedMembers.FindScopeStruct(use, semanticModel) != null;

    // ?.Items[1], ?[i].Tag = v, ?[i] /= v: the managed copy passes the location by reference to a function (the race
    // entries that report it, the helper of a division), and a binding cannot stand in that call outside its access,
    // so the location is written on the variable. A location that is only a binding (?[i]) is not reported and stays
    // as written
    private static bool IsWrappedLocationOnBinding(ExpressionSyntax use, ConditionalAccessExpressionSyntax access,
        SemanticModel semanticModel)
    {
        var location = use is AssignmentExpressionSyntax division &&
                       ManagedDivision.Plan(division, semanticModel) != null
            ? division.Left
            : ManagedRaceAccess.IsReported(use, semanticModel) ? use : null;
        return location is not null && StartsWithBinding(location) && FindOwner(location) == access;
    }

    /// <summary>
    /// <paramref name="visited"/>, the rewritten copy of <paramref name="node"/>, which has to keep its bindings where
    /// C# reads them: the part of <c>WhenNotNull</c> that starts with a binding is not the argument of a call.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The rewrite wrapped the part that starts with a binding, which C# rejects: <see cref="NeedsReceiverVariable"/>
    /// does not list the rewrite.
    /// </exception>
    public static SyntaxNode? CheckBindings(ConditionalAccessExpressionSyntax node, SyntaxNode? visited) =>
        visited is not ConditionalAccessExpressionSyntax access || IsRootedInBinding(access.WhenNotNull)
            ? visited
            : throw new InvalidOperationException(
                $"The managed rewrite of '{node}' wrapped a binding of it, which NeedsReceiverVariable does not list.");

    // The part of a WhenNotNull that reads the binding: the target of an assignment, the operand of ++ and --, or the
    // receiver chain
    private static bool IsRootedInBinding(ExpressionSyntax whenNotNull) => whenNotNull switch
    {
        AssignmentExpressionSyntax assignment => IsRootedInBinding(assignment.Left),
        ConditionalAccessExpressionSyntax nested => IsRootedInBinding(nested.Expression),
        PostfixUnaryExpressionSyntax postfix => IsRootedInBinding(postfix.Operand),
        _ => StartsWithBinding(whenNotNull)
    };

    /// <summary>
    /// Whether <paramref name="node"/> is a statement: it is used as one, it is the <c>WhenNotNull</c> of an access
    /// that is (the inner access of <c>h?.Data?.M();</c>), or it is the expression body of a void method, local
    /// function or lambda, or of a <c>Gpu.ForUnroll</c> or <c>Gpu.SyncGrid</c> lambda, which is inlined as a statement.
    /// Decided on the node of the user's tree that <paramref name="node"/> stands for: the inner access of a chain is
    /// planned on a tree of its own.
    /// </summary>
    public static bool IsStatement(ExpressionSyntax node, SemanticModel semanticModel)
    {
        var original = semanticModel.GetOriginalNode(node) as ExpressionSyntax ?? node;
        return IsInStatementPosition(original, semanticModel.Compilation);
    }

    /// <summary>
    /// Whether the value of <paramref name="node"/> is dropped where C# takes only a call or an assignment: it is a
    /// statement (<see cref="IsStatement"/>), or an initializer or incrementor of a <c>for</c>, which unlike a
    /// statement cannot become a block.
    /// </summary>
    public static bool IsValueDropped(ExpressionSyntax node, SemanticModel semanticModel)
    {
        var original = semanticModel.GetOriginalNode(node) as ExpressionSyntax ?? node;
        var whole = original;
        while (whole.Parent is ConditionalAccessExpressionSyntax outer && outer.WhenNotNull == whole)
        {
            whole = outer;
        }

        return IsInForHead(whole) || IsInStatementPosition(original, semanticModel.Compilation);
    }

    /// <summary>Whether <paramref name="node"/> is an initializer or incrementor of a <c>for</c>.</summary>
    public static bool IsInForHead(ExpressionSyntax node, SemanticModel semanticModel) =>
        IsInForHead(semanticModel.GetOriginalNode(node) as ExpressionSyntax ?? node);

    private static bool IsInForHead(ExpressionSyntax original) =>
        original.Parent is ForStatementSyntax loop && loop.Condition != original;

    private static bool IsInStatementPosition(ExpressionSyntax node, Compilation compilation) =>
        node.Parent switch
        {
            ExpressionStatementSyntax => true,
            ConditionalAccessExpressionSyntax outer when outer.WhenNotNull == node =>
                IsInStatementPosition(outer, compilation),
            AnonymousFunctionExpressionSyntax lambda when lambda.ExpressionBody == node =>
                compilation.ContainsSyntaxTree(lambda.SyntaxTree) &&
                IsStatementLambda(lambda, compilation.GetCachedSemanticModel(lambda.SyntaxTree)),
            ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax { ReturnType: var returnType } } =>
                IsVoid(returnType),
            ArrowExpressionClauseSyntax { Parent: LocalFunctionStatementSyntax { ReturnType: var returnType } } =>
                IsVoid(returnType),
            _ => false
        };

    private static bool IsVoid(TypeSyntax type) =>
        type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword };

    // A lambda whose expression body is a statement: one that returns void, or the body of a Gpu.ForUnroll or
    // Gpu.SyncGrid, which is inlined as a statement
    private static bool IsStatementLambda(AnonymousFunctionExpressionSyntax lambda, SemanticModel semanticModel) =>
        SplitPointPlacement.IsInlinedMacroBody(lambda, semanticModel) ||
        semanticModel.GetSymbolInfo(lambda).Symbol is IMethodSymbol { ReturnsVoid: true };

    /// <summary>
    /// The access that is the whole expression body of <paramref name="callable"/> (a local function, a lambda or the
    /// arrow body of a method) when that body is a statement and the access needs the pattern variable: the managed
    /// copy writes it as a block body (<c>void F() =&gt; q?[t].M();</c>).
    /// </summary>
    public static ConditionalAccessExpressionSyntax? GetVoidBodyAccess(SyntaxNode callable,
        SemanticModel semanticModel) =>
        callable switch
        {
            LocalFunctionStatementSyntax function => function.ExpressionBody?.Expression,
            AnonymousFunctionExpressionSyntax lambda => lambda.ExpressionBody,
            ArrowExpressionClauseSyntax arrow => arrow.Expression,
            _ => null
        } is ConditionalAccessExpressionSyntax access &&
        IsStatement(access, semanticModel) &&
        NeedsReceiverVariable(access, semanticModel)
            ? access
            : null;

    /// <summary>
    /// <c>(r is { } t ? (R)(&lt;access on t&gt;) : default(R))</c> for <paramref name="node"/>, whose receiver and
    /// <c>WhenNotNull</c> the managed rewriter has rewritten into <paramref name="receiver"/> and
    /// <paramref name="whenNotNull"/>.
    /// </summary>
    public static ExpressionSyntax CreateValue(ConditionalAccessExpressionSyntax node, ExpressionSyntax receiver,
        ExpressionSyntax whenNotNull, string variable, SemanticModel semanticModel)
    {
        var type = semanticModel.GetTypeSymbol(node) ??
                   throw new InvalidOperationException($"The type of the access '{node}' did not resolve.");
        // Only the outermost Nullable<T> is spelled out: the managed source is printed by NormalizeWhitespace, which
        // writes (int? ) for a cast to int?. A nullable inside another type (an array, a tuple element) keeps its T?
        // form, which the printer spaces the same way and the compiler accepts
        var typeSyntax = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n
            ? CreateNullableType(n)
            : type.ToCsharpTypeSyntax();
        return SyntaxFactory.ParenthesizedExpression(
            SyntaxFactory.ConditionalExpression(
                CreateTest(receiver, variable),
                SyntaxFactory.CastExpression(typeSyntax,
                    SyntaxFactory.ParenthesizedExpression(
                        ConditionalAccess.ReplaceBindings(whenNotNull, SyntaxFactory.IdentifierName(variable)))),
                SyntaxFactory.DefaultExpression(typeSyntax)
            )
        );
    }

    // global::System.Nullable<T>
    private static TypeSyntax CreateNullableType(INamedTypeSymbol nullable) =>
        SyntaxFactory.QualifiedName(
            SyntaxFactory.AliasQualifiedName(
                SyntaxFactory.IdentifierName(SyntaxFactory.Token(SyntaxKind.GlobalKeyword)),
                SyntaxFactory.IdentifierName("System")),
            SyntaxFactory.GenericName(SyntaxFactory.Identifier("Nullable"))
                .WithTypeArgumentList(SyntaxFactory.TypeArgumentList(
                    SyntaxFactory.SingletonSeparatedList(nullable.TypeArguments[0].ToCsharpTypeSyntax())))
        );

    /// <summary>
    /// <c>if (r is { } t) { &lt;access on t&gt; }</c> for an access used as a statement; <paramref name="body"/> is
    /// the statement written for its <c>WhenNotNull</c>.
    /// </summary>
    public static StatementSyntax CreateStatement(ExpressionSyntax receiver, StatementSyntax body, string variable) =>
        SyntaxFactory.IfStatement(
            CreateTest(receiver, variable),
            SyntaxFactory.Block(ConditionalAccess.ReplaceBindings(body, SyntaxFactory.IdentifierName(variable)))
        );

    // r is { } t
    private static ExpressionSyntax CreateTest(ExpressionSyntax receiver, string variable) =>
        SyntaxFactory.IsPatternExpression(
            SyntaxFactory.ParenthesizedExpression(receiver.WithoutTrivia()),
            SyntaxFactory.RecursivePattern()
                .WithPropertyPatternClause(SyntaxFactory.PropertyPatternClause())
                .WithDesignation(SyntaxFactory.SingleVariableDesignation(SyntaxFactory.Identifier(variable)))
        );

    // A reduced call on the receiver (?.M()) or whose receiver chain starts with a binding (?[i].M(), ?.A.B.M())
    private static bool IsCallOnBinding(InvocationExpressionSyntax call) =>
        call.Expression switch
        {
            MemberBindingExpressionSyntax => true,
            MemberAccessExpressionSyntax access => StartsWithBinding(access.Expression),
            _ => false
        };

    private static bool StartsWithBinding(ExpressionSyntax receiver) =>
        receiver switch
        {
            MemberBindingExpressionSyntax or ElementBindingExpressionSyntax => true,
            MemberAccessExpressionSyntax member => StartsWithBinding(member.Expression),
            ElementAccessExpressionSyntax element => StartsWithBinding(element.Expression),
            InvocationExpressionSyntax invocation => StartsWithBinding(invocation.Expression),
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed =>
                StartsWithBinding(suppressed.Operand),
            _ => false
        };

    // The access whose bindings node reads: the nearest one that holds node in its WhenNotNull
    private static ConditionalAccessExpressionSyntax? FindOwner(SyntaxNode node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if (parent is ConditionalAccessExpressionSyntax access && access.WhenNotNull == current)
            {
                return access;
            }
        }

        return null;
    }
}
