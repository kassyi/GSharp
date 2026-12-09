namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Finds the uses, in a managed kernel body, of a property or an indexer of a generic struct that declares
/// <c>SharedMemory&lt;T&gt;</c> (#543). Such an accessor is emitted for each closed struct type on CUDA and on the
/// native CPU path, so its declarations are one buffer per closed type; the managed path runs the one compiled
/// accessor, so the use that reaches it enters a type-key scope of the closed struct
/// (<c>ManagedGpuContext.BeginTypeKeyScope</c>) that salts the key of the declaration. The managed bodies that hold such
/// a use are the kernels and the device functions that <see cref="ManagedRewriteClassifier"/> lists.
/// </summary>
/// <remarks>
/// A static or instance method of a generic struct is emitted once for the struct definition, in every dialect, so it
/// takes no scope; a constructor has its own wrap (<c>ManagedExecutionRewriter.TryWrapGenericStructConstructor</c>).
/// </remarks>
internal static class ManagedTypeKeyedMembers
{
    // The answer for a struct definition does not change within a compilation, and a use of a member asks for it again
    private static readonly PerCompilationSymbolCache<INamedTypeSymbol, bool> s_declares = new();

    /// <summary>
    /// Returns the closed struct whose type-key scope <paramref name="use"/> enters, or <see langword="null"/> when the
    /// use needs none or cannot have one (a store through a <c>ref</c>, an object initializer, a ref-like value).
    /// </summary>
    /// <remarks>
    /// A use that reads a property or an indexer, or an assignment that writes one, is an expression that a call can
    /// wrap. The target of an assignment or an increment is not wrapped itself: its assignment or increment is.
    /// </remarks>
    public static INamedTypeSymbol? FindScopeStruct(ExpressionSyntax use, SemanticModel model)
    {
        var property = GetUsedProperty(use, model);
        if (property is null || !IsWrappable(use, property))
        {
            return null;
        }

        var closedStruct = property.ContainingType;
        return closedStruct is { TypeKind: TypeKind.Struct, IsGenericType: true } &&
               DeclaresSharedMemoryInStruct(closedStruct, model.Compilation)
            ? closedStruct
            : null;
    }

    private static IPropertySymbol? GetUsedProperty(ExpressionSyntax use, SemanticModel model) =>
        use switch
        {
            MemberAccessExpressionSyntax or ElementAccessExpressionSyntax => model.GetSymbol(use) as IPropertySymbol,
            AssignmentExpressionSyntax assignment => assignment.Left is MemberAccessExpressionSyntax or
                ElementAccessExpressionSyntax
                ? model.GetSymbol(assignment.Left) as IPropertySymbol
                : null,
            PrefixUnaryExpressionSyntax unary when IsIncrementOrDecrement(unary.Kind()) =>
                GetTargetProperty(unary.Operand, model),
            PostfixUnaryExpressionSyntax unary when IsIncrementOrDecrement(unary.Kind()) =>
                GetTargetProperty(unary.Operand, model),
            _ => null
        };

    private static IPropertySymbol? GetTargetProperty(ExpressionSyntax target, SemanticModel model) =>
        target is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax
            ? model.GetSymbol(target) as IPropertySymbol
            : null;

    private static bool IsWrappable(ExpressionSyntax use, IPropertySymbol property)
    {
        // The call can wrap a value; it cannot wrap a variable, a reference or a type that C# keeps out of a type
        // argument
        if (property.ReturnsByRef || property.ReturnsByRefReadonly || property.Type.IsRefLikeType)
        {
            return false;
        }

        switch (use)
        {
            case MemberAccessExpressionSyntax or ElementAccessExpressionSyntax:
                // A target is wrapped through its assignment or increment; a ref argument cannot be wrapped
                return !IsStoreTarget(use) && use.Parent is not ArgumentSyntax { RefKindKeyword.RawKind: not 0 };
            default:
                // An assignment inside an object initializer is a member initializer, not an expression
                return use.Parent is not InitializerExpressionSyntax &&
                       use.Parent is not ArgumentSyntax { RefKindKeyword.RawKind: not 0 };
        }
    }

    private static bool IsStoreTarget(ExpressionSyntax use) =>
        use.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == use,
            PrefixUnaryExpressionSyntax unary => IsIncrementOrDecrement(unary.Kind()),
            PostfixUnaryExpressionSyntax unary => IsIncrementOrDecrement(unary.Kind()),
            _ => false
        };

    private static bool IsIncrementOrDecrement(SyntaxKind kind) =>
        kind is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression or
            SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression;

    /// <summary>
    /// Whether a member of <paramref name="structType"/> holds a <c>SharedMemory&lt;T&gt;</c> creation. The scope of a
    /// use stays open while the accessor runs, so a creation in a member that the used one calls (of the same closed
    /// struct) is salted too: the struct is the unit, not the member.
    /// </summary>
    public static bool DeclaresSharedMemoryInStruct(INamedTypeSymbol structType, Compilation compilation)
    {
        var definition = structType.OriginalDefinition;
        return s_declares.For(compilation).GetOrAdd(definition, d => FindSharedMemoryCreation(d, compilation));
    }

    private static bool FindSharedMemoryCreation(INamedTypeSymbol definition, Compilation compilation)
    {
        foreach (var syntaxRef in definition.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax() is TypeDeclarationSyntax typeDecl)
            {
                var model = compilation.GetCachedSemanticModel(syntaxRef.SyntaxTree);
                foreach (var node in typeDecl.DescendantNodes())
                {
                    if (node is BaseObjectCreationExpressionSyntax creation &&
                        model.GetTypeSymbol(creation).IsSharedMemoryType())
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
