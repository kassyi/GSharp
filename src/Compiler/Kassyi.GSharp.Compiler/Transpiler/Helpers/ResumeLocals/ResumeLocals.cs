namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.ResumeLocals;

/// <summary>
/// Decides which hoisted locals of a state machine stay out of its frame and are declared again before the state switch
/// on every resume, and writes their initialization where they are declared.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] A ref struct (a span) cannot be a field of the managed frame class, and a stackalloc pointer points into the
/// stack of one call of the state function: copied into the frame, it is null on the native CPU dialect and dangles in
/// managed code. The analyzer rejects such a local when it is live across a split point (GSH0039, GSH0041,
/// <c>CrossBarrierLiveness</c>), so every state that uses it either declares it or assigns it first; declaring its
/// storage again on each resume keeps its memory. The lowering (<c>ContextHoister</c>) still hoists it by its text, and
/// both dialects turn its accesses back into a local (<c>ContextLocalRewriter</c>).
/// </para>
/// <para>
/// <c>SharedMemory&lt;T&gt;</c> is excluded here, in one place: the native frame keeps it where the launcher and the
/// declaration place it (<see cref="IsRedeclared"/> with <c>sharedMemoryInFrame</c>), and the managed path declares it
/// on every resume only to find its region again (<see cref="ResumeLocalKind.Initialized"/>), so where and in which
/// order regions are placed stays the decision of the shared memory emitters.
/// </para>
/// <para>
/// Only the storage moves before the switch. The initializer stays where the local is declared, as an assignment, so it
/// runs in the order C# runs it and reads the locals assigned before it. A stackalloc gives zeroed memory each time it
/// runs (unless <c>[SkipLocalsInit]</c> applies), so the memory is zeroed again there, also in the next iteration of a
/// loop within the same resume; a collection expression of constants or expressions (without a spread) writes its
/// elements there in the same way.
/// </para>
/// </remarks>
internal static class ResumeLocals
{
    /// <summary>
    /// Whether the hoisted local <paramref name="field"/> of type <paramref name="type"/> is declared again on every resume.
    /// </summary>
    /// <param name="field">The declarator of the hoisted local.</param>
    /// <param name="type">Its type (<see cref="HoistedFieldTypeResolver.Resolve"/>).</param>
    /// <param name="sharedMemoryInFrame">
    /// Whether a <c>SharedMemory&lt;T&gt;</c> local stays in the frame: on the native CPU dialect the launcher sets it up
    /// there (it is a ref struct, but its memory belongs to the block, not to the call).
    /// </param>
    public static bool IsRedeclared(VariableDeclaratorSyntax field, ITypeSymbol type, bool sharedMemoryInFrame) =>
        (type.IsRefLikeType && !(sharedMemoryInFrame && type.IsSharedMemoryType())) || IsStackAllocPointer(field, type);

    /// <summary>How the resume local <paramref name="field"/> of type <paramref name="type"/> is declared and initialized.</summary>
    public static ResumeLocal Describe(VariableDeclaratorSyntax field, ITypeSymbol type, SemanticModel semanticModel)
    {
        if (type.IsSharedMemoryType())
        {
            return new ResumeLocal(field, type, ResumeLocalKind.Initialized, null, 0);
        }

        var elementType = type switch
        {
            IPointerTypeSymbol pointer => pointer.PointedAtType,
            INamedTypeSymbol span when span.IsSpanOrReadOnlySpan() => span.TypeArguments[0],
            _ => null
        };
        if (field.Initializer?.Value is not { } value)
        {
            return new ResumeLocal(field, type, ResumeLocalKind.Bound, null, 0);
        }

        if (value is CollectionExpressionSyntax collection &&
            elementType != null &&
            collection.Elements
                .AsStackEnumerable()
                .All(static e => e is ExpressionElementSyntax))
        {
            return new ResumeLocal(field, type, ResumeLocalKind.StackAlloc, elementType, collection.Elements.Count);
        }

        if (!ContainsStackAlloc(value))
        {
            return new ResumeLocal(field, type, ResumeLocalKind.Bound, null, 0);
        }

        var isConstant = TryGetStackAllocLength(value, semanticModel, out var length, out var unsupported);
        return elementType != null && isConstant
            ? new ResumeLocal(field, type, ResumeLocalKind.StackAlloc, elementType, length)
            : new ResumeLocal(field, type, ResumeLocalKind.Unsupported, null, 0, unsupported ?? value);
    }

    /// <summary>
    /// The element count of <paramref name="value"/> when it is a stackalloc of a constant size (<c>stackalloc T[n]</c>
    /// with a constant <c>n</c>, or with elements); otherwise the node to report as a dynamic array size: the size
    /// expression, or the stackalloc inside another expression (<c>(int*)stackalloc byte[16]</c>).
    /// </summary>
    public static bool TryGetStackAllocLength(ExpressionSyntax value, SemanticModel semanticModel, out int length,
        out SyntaxNode? unsupported)
    {
        length = 0;
        unsupported = null;
        switch (value)
        {
            case StackAllocArrayCreationExpressionSyntax { Type: ArrayTypeSyntax { RankSpecifiers: [{ Sizes: [var size] }] } } creation
                when size is not OmittedArraySizeExpressionSyntax:
                if (semanticModel.GetSafeConstantValue(size) is { HasValue: true, Value: int constant })
                {
                    length = constant;
                    return true;
                }

                if (creation.Initializer is { } explicitElements)
                {
                    length = explicitElements.Expressions.Count;
                    return true;
                }

                unsupported = size;
                return false;
            case StackAllocArrayCreationExpressionSyntax { Initializer: { } elements }:
                length = elements.Expressions.Count;
                return true;
            case ImplicitStackAllocArrayCreationExpressionSyntax implicitCreation:
                length = implicitCreation.Initializer.Expressions.Count;
                return true;
            default:
                unsupported = value.DescendantNodes()
                    .AsStackEnumerable()
                    .FirstOrDefault(static node =>
                        node is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax
                    ) ?? value;
                return false;
        }
    }

    /// <summary>Whether <paramref name="value"/> holds a stackalloc anywhere.</summary>
    public static bool ContainsStackAlloc(ExpressionSyntax value) =>
        value.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(static node => node is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax);

    /// <summary>The name of the C++ array behind the stackalloc pointer named <paramref name="pointer"/>.</summary>
    public static string StackStorageName(string pointer) => GSharpInternalNames.Lowering.StackStoragePrefix + pointer;

    /// <summary>
    /// The statement that takes the place of the declaration of <paramref name="local"/> in the body, or
    /// <see langword="null"/> when nothing remains there.
    /// </summary>
    /// <param name="local">The resume local.</param>
    /// <param name="name">The reference to the local.</param>
    /// <param name="value">Its initializer, with the accesses inside it already rewritten.</param>
    /// <param name="storage">
    /// The stackalloc storage that the local is bound to (the managed storage, or the native C++ array of a pointer), or
    /// <see langword="null"/> for a native span, which is the C++ array itself.
    /// </param>
    /// <param name="zeroFill">Whether a stackalloc gives zeroed memory (<see cref="SymbolExtensions.AreLocalsZeroed"/> of the method).</param>
    public static StatementSyntax? CreateInitialization(ResumeLocal local, SimpleNameSyntax name, ExpressionSyntax value,
        SimpleNameSyntax? storage, bool zeroFill)
    {
        switch (local.Kind)
        {
            // [WHY] An unsupported stackalloc is reported where its storage would be written (GSH0003); writing the
            // stackalloc where it was declared as well would report it a second time
            case ResumeLocalKind.Initialized or ResumeLocalKind.Unsupported:
                return null;
            case ResumeLocalKind.Bound:
                return Assign(name, value);
        }

        var statements = ImmutableArray.CreateBuilder<StatementSyntax>();
        if (storage != null)
        {
            statements.Add(Assign(name, storage));
        }

        var memory = storage ?? name;
        if (GetElements(value) is { } elements)
        {
            for (var i = 0; i < elements.Length; i++)
            {
                statements.Add(Assign(ElementAt(memory, Literal(i)), elements[i]));
            }
        }
        else if (zeroFill)
        {
            statements.Add(CreateZeroFill(memory, local.Length));
        }

        return SyntaxFactory.Block(statements);
    }

    // int* p = stackalloc int[n];
    private static bool IsStackAllocPointer(VariableDeclaratorSyntax field, ITypeSymbol type) =>
        type is IPointerTypeSymbol && field.Initializer?.Value is { } value && ContainsStackAlloc(value);

    private static ImmutableArray<ExpressionSyntax>? GetElements(ExpressionSyntax value)
    {
        switch (value)
        {
            case StackAllocArrayCreationExpressionSyntax { Initializer: { } initializer }:
                return CopyExpressions(initializer.Expressions);
            case ImplicitStackAllocArrayCreationExpressionSyntax implicitCreation:
                return CopyExpressions(implicitCreation.Initializer.Expressions);
            case CollectionExpressionSyntax collection:
            {
                var elements = ImmutableArray.CreateBuilder<ExpressionSyntax>(collection.Elements.Count);
                collection.Elements
                    .AsStackEnumerable()
                    .OfType<ExpressionElementSyntax>()
                    .Select(static e => e.Expression)
                    .AddTo(elements);
                return elements.ToImmutable();
            }
            default:
                return null;
        }
    }

    private static ImmutableArray<ExpressionSyntax> CopyExpressions(
        SeparatedSyntaxList<ExpressionSyntax> expressions)
    {
        var elements = ImmutableArray.CreateBuilder<ExpressionSyntax>(expressions.Count);
        expressions
            .AsStackEnumerable()
            .AddTo(elements);
        return elements.MoveToImmutable();
    }

    // for (var __gsharp_resume_fill = 0; __gsharp_resume_fill < <length>; __gsharp_resume_fill++) <memory>[__gsharp_resume_fill] = default;
    private static ForStatementSyntax CreateZeroFill(SimpleNameSyntax memory, int length)
    {
        var index = SyntaxFactory.IdentifierName(GSharpInternalNames.Lowering.ResumeFillIndex);
        var declaration = SyntaxFactory.VariableDeclaration(
            // var (auto): a synthesized declaration has no symbol for the emitter to resolve int from
            SyntaxFactory.IdentifierName("var"),
            SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.VariableDeclarator(index.Identifier)
                    .WithInitializer(SyntaxFactory.EqualsValueClause(Literal(0)))
            )
        );
        var condition = SyntaxFactory.BinaryExpression(SyntaxKind.LessThanExpression, index, Literal(length));
        var increment = SyntaxFactory.PostfixUnaryExpression(SyntaxKind.PostIncrementExpression, index);
        // the loop counts from 0 below the length of the memory it clears, so the element needs no bounds check
        var element = ElementAt(memory, index)
            .WithAdditionalAnnotations(new SyntaxAnnotation(ElementBounds.InRangeElementAnnotationKind));
        var clear = Assign(element, SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression));
        return SyntaxFactory.ForStatement(
            declaration,
            SyntaxFactory.SeparatedList<ExpressionSyntax>(),
            condition,
            SyntaxFactory.SingletonSeparatedList<ExpressionSyntax>(increment),
            clear
        );
    }

    /// <summary>
    /// <c>&lt;name&gt; = null;</c>: the native binding of a stackalloc pointer of length 0, which has no C++ array (a
    /// zero-length array is ill-formed in C++).
    /// </summary>
    public static StatementSyntax AssignNull(SimpleNameSyntax name) =>
        Assign(name, SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression));

    // <target> = <value>;
    private static ExpressionStatementSyntax Assign(ExpressionSyntax target, ExpressionSyntax value) =>
        SyntaxFactory.ExpressionStatement(
            SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, target, value.WithoutTrivia())
        );

    // <memory>[<index>]
    private static ElementAccessExpressionSyntax ElementAt(ExpressionSyntax memory, ExpressionSyntax index) =>
        SyntaxFactory.ElementAccessExpression(
            memory.WithoutTrivia(),
            SyntaxFactory.BracketedArgumentList(SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(index)))
        );

    private static LiteralExpressionSyntax Literal(int value) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(value));
}
