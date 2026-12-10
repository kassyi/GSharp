namespace Kassyi.GSharp.Compiler.Lowering;

/// <summary>
/// Lowers <c>foreach</c> statements that contain a phase barrier into <c>for</c> loops (for arrays and spans) prior to
/// <see cref="LoopRewriter"/>.
/// </summary>
public class ForEachRewriter(SemanticModel? semanticModel = null) : SplitPointBlockRewriter
{
    private int _loopCounter;

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
    {
        if (!BarrierHelper.ContainsPhaseBarrier(node))
        {
            return base.VisitForEachStatement(node);
        }

        var id = _loopCounter++;
        var expr = ((ExpressionSyntax)Visit(node.Expression)).WithoutTrivia();
        var body = (StatementSyntax)Visit(node.Statement);

        return LowerArrayForEach(
            node,
            expr,
            body,
            id,
            GetNullCheckPlace(node.Expression),
            NeedsElementCast(node),
            IsArraySegment(node.Expression));
    }

    private bool NeedsElementCast(ForEachStatementSyntax node) =>
        semanticModel != null &&
        semanticModel.GetTypeSymbol(node.Expression).TryGetArrayLikeElementType(out var elementType) &&
        ForEachElementConversion.GetTarget(node, elementType, semanticModel) != null;

    private bool IsArraySegment(ExpressionSyntax source) =>
        semanticModel != null && ArrayViewMethods.IsArraySegment(semanticModel.GetTypeSymbol(source));

    // [WHY] foreach over a null array throws NullReferenceException at the loop entry in C# (#706), and foreach over a
    // default ArraySegment<T> InvalidOperationException (#1828). The source is checked once, where the lowered local is
    // initialized; the decision and the place of the source expression travel in an ArrayNullCheckAnnotationKind (or
    // SegmentCheckAnnotationKind) annotation on the initializer, which ContextHoister keeps.
    private string? GetNullCheckPlace(ExpressionSyntax source) =>
        semanticModel != null && (ArrayNullCheck.NeedsCheck(source, semanticModel) || IsArraySegment(source))
            ? SourcePlace.Format(semanticModel, source)
            : null;

    // {
    //     var __gsharp_foreach_src_<id> = <expr>;
    //     for (int __gsharp_foreach_i_<id> = 0;
    //          __gsharp_foreach_i_<id> < __gsharp_foreach_src_<id>.Length;  (.Count for an ArraySegment<T>)
    //          __gsharp_foreach_i_<id>++)
    //     {
    //         <T> <x> = __gsharp_foreach_src_<id>[__gsharp_foreach_i_<id>];
    //         <body>
    //     }
    // }
    internal static BlockSyntax LowerArrayForEach(
        ForEachStatementSyntax node,
        ExpressionSyntax expr,
        StatementSyntax body,
        int id,
        string? nullCheckPlace = null,
        bool castElement = false,
        bool isSegment = false)
    {
        var annotations = ImmutableArray.CreateRange(
            node.GetAnnotations(LoweringAnnotations.OriginalSpanAnnotationKind)
        );
        var srcName = $"{GSharpInternalNames.Lowering.ForEachSourcePrefix}{id}";
        var indexName = $"{GSharpInternalNames.Lowering.ForEachIndexPrefix}{id}";

        var srcStatement = DeclareSource(srcName, expr, nullCheckPlace, isSegment, annotations);
        var itemStatement = DeclareItem(node, srcName, indexName, castElement, annotations);
        var forStatement = SyntaxFactory.ForStatement(
            DeclareIndex(indexName, annotations),
            SyntaxFactory.SeparatedList<ExpressionSyntax>(),
            IndexInRange(indexName, srcName, isSegment, annotations),
            SyntaxFactory.SingletonSeparatedList<ExpressionSyntax>(IncrementIndex(indexName, annotations)),
            PrependItem(itemStatement, body).WithAdditionalAnnotations(annotations)
        ).WithAdditionalAnnotations(annotations);

        return SyntaxFactory.Block(srcStatement, forStatement).WithAdditionalAnnotations(annotations);
    }

    // var __gsharp_foreach_src_<id> = <expr>;
    // The source carries the null check decision when one is needed (GetNullCheckPlace)
    private static LocalDeclarationStatementSyntax DeclareSource(
        string srcName,
        ExpressionSyntax expr,
        string? nullCheckPlace,
        bool isSegment,
        ImmutableArray<SyntaxAnnotation> annotations)
    {
        var kind = isSegment
            ? LoweringAnnotations.SegmentCheckAnnotationKind
            : LoweringAnnotations.ArrayNullCheckAnnotationKind;
        var source = nullCheckPlace == null
            ? expr
            : expr.WithAdditionalAnnotations(new SyntaxAnnotation(kind, nullCheckPlace));
        return LoweringSyntax.DeclareLocal(srcName, source).WithAdditionalAnnotations(annotations);
    }

    // int __gsharp_foreach_i_<id> = 0
    private static VariableDeclarationSyntax DeclareIndex(
        string indexName,
        ImmutableArray<SyntaxAnnotation> annotations)
    {
        var indexDeclarator = SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(indexName))
            .WithInitializer(
                SyntaxFactory.EqualsValueClause(
                    SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(0))
                )
            )
            .WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.ForEachIndexAnnotationKind));
        return SyntaxFactory.VariableDeclaration(
            SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.IntKeyword)),
            SyntaxFactory.SingletonSeparatedList(indexDeclarator)
        ).WithAdditionalAnnotations(annotations);
    }

    // __gsharp_foreach_i_<id> < __gsharp_foreach_src_<id>.Length (.Count for an ArraySegment<T>, which has no Length)
    private static BinaryExpressionSyntax IndexInRange(
        string indexName,
        string srcName,
        bool isSegment,
        ImmutableArray<SyntaxAnnotation> annotations) =>
        SyntaxFactory.BinaryExpression(
            SyntaxKind.LessThanExpression,
            SyntaxFactory.IdentifierName(indexName),
            SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxFactory.IdentifierName(srcName)
                    .WithAdditionalAnnotations(
                        new SyntaxAnnotation(LoweringAnnotations.ForEachArraySourceAnnotationKind)),
                SyntaxFactory.IdentifierName(isSegment ? "Count" : "Length")
            )
        ).WithAdditionalAnnotations(annotations);

    // __gsharp_foreach_i_<id>++
    private static PostfixUnaryExpressionSyntax IncrementIndex(
        string indexName,
        ImmutableArray<SyntaxAnnotation> annotations) =>
        SyntaxFactory.PostfixUnaryExpression(
            SyntaxKind.PostIncrementExpression,
            SyntaxFactory.IdentifierName(indexName)
        ).WithAdditionalAnnotations(annotations);

    // <T> <x> = __gsharp_foreach_src_<id>[__gsharp_foreach_i_<id>];
    // <T> <x> = (<T>)__gsharp_foreach_src_<id>[__gsharp_foreach_i_<id>]; when the element converts (castElement)
    private static LocalDeclarationStatementSyntax DeclareItem(
        ForEachStatementSyntax node,
        string srcName,
        string indexName,
        bool castElement,
        ImmutableArray<SyntaxAnnotation> annotations)
    {
        ExpressionSyntax elementAccess = SyntaxFactory.ElementAccessExpression(
            SyntaxFactory.IdentifierName(srcName),
            SyntaxFactory.BracketedArgumentList(
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(indexName))
                )
            )
        ).WithAdditionalAnnotations(annotations)
            .WithAdditionalAnnotations(new SyntaxAnnotation(ElementBounds.InRangeElementAnnotationKind));
        if (castElement)
        {
            elementAccess = SyntaxFactory.CastExpression(node.Type.WithoutTrivia(), elementAccess)
                .WithAdditionalAnnotations(annotations);
        }

        var itemDeclarator = SyntaxFactory.VariableDeclarator(node.Identifier.WithoutTrivia())
            .WithInitializer(SyntaxFactory.EqualsValueClause(elementAccess))
            .WithAdditionalAnnotations(annotations);
        return SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(
                node.Type.WithoutTrivia(),
                SyntaxFactory.SingletonSeparatedList(itemDeclarator)
            )
        ).WithAdditionalAnnotations(annotations);
    }

    // { <item declaration> <body statements> }: a block body is inlined, any other statement follows the item
    private static BlockSyntax PrependItem(LocalDeclarationStatementSyntax itemStatement, StatementSyntax body)
    {
        var bodyStatements = ImmutableArray.CreateBuilder<StatementSyntax>();
        bodyStatements.Add(itemStatement);
        AddInlined(bodyStatements, body);
        return SyntaxFactory.Block(bodyStatements);
    }
}
