using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// A conversion or a truth test whose closed struct needs a type-key scope: <paramref name="Result"/> is the type that
/// the conversion produces, and <see langword="null"/> for <c>operator true</c> (the result is a <c>bool</c>).
/// </summary>
internal readonly record struct TypeKeyedOperator(INamedTypeSymbol Struct, ITypeSymbol? Result);

/// <summary>
/// Finds the uses, in a managed kernel body, of a property or an indexer of a generic struct that declares
/// <c>SharedMemory&lt;T&gt;</c> (#543). Such an accessor is emitted for each closed struct type on CUDA and on the
/// native CPU path, so its declarations are one buffer per closed type; the managed path runs the one compiled
/// accessor, so the use that reaches it enters a type-key scope of the closed struct
/// (<c>ManagedGpuContext.BeginTypeKeyScope</c>) that salts the key of the declaration. The managed bodies that hold
/// such a use are the kernels and the device functions that <see cref="ManagedRewriteClassifier"/> lists.
/// </summary>
/// <remarks>
/// A static or instance method of a generic struct is emitted once for the struct definition, in every dialect, so it
/// takes no scope. A creation or a <c>with</c> is wrapped for its constructor and its initializer
/// (<see cref="TypeKeyedCreations"/>).
/// </remarks>
internal static class ManagedTypeKeyedMembers
{
    // The answer for a struct definition does not change within a compilation, and a use of a member asks for it again
    private static readonly PerCompilationSymbolCache<INamedTypeSymbol, bool> s_declares = new();

    /// <summary>
    /// Returns the closed struct whose type-key scope <paramref name="use"/> enters, or <see langword="null"/> when the
    /// use needs none or cannot have one (<see cref="HasNoWrap"/>, or members of two closed structs).
    /// </summary>
    /// <remarks>
    /// A use that reads a property or an indexer, or an assignment that writes one, is an expression that a call can
    /// wrap. The target of an assignment or an increment is not wrapped itself, inside parentheses or a deconstruction
    /// too: its assignment or increment is. A deconstruction is wrapped as a whole when the properties and indexers it
    /// writes belong to one closed struct. A property that returns by reference is wrapped itself wherever it stands:
    /// the call returns the reference.
    /// </remarks>
    public static INamedTypeSymbol? FindScopeStruct(ExpressionSyntax use, SemanticModel model)
    {
        if (use is AssignmentExpressionSyntax { Left: TupleExpressionSyntax targets } deconstruction &&
            deconstruction.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            INamedTypeSymbol? first = null;
            INamedTypeSymbol? other = null;
            FindDeconstructionStructs(targets, model, ref first, ref other);
            return other is null ? first : null;
        }

        if (use is BaseObjectCreationExpressionSyntax or WithExpressionSyntax or CollectionExpressionSyntax)
        {
            return TypeKeyedCreations.FindScopeStruct(use, model, out _, out _);
        }

        // A name inside nameof is read by nothing, and the operator takes no call in place of its name
        var property = GetUsedProperty(use, model);
        if (property is null || !IsWrappable(use, property) || NameofOperator.Encloses(use, model))
        {
            return null;
        }

        return GetScopeStruct(property, model.Compilation);
    }

    /// <summary>
    /// Adds to <paramref name="into"/>, from the inside out, the user-defined conversions and the <c>operator true</c>
    /// that C# runs on the value of <paramref name="use"/> and whose closed struct needs a type-key scope
    /// (<see cref="TypeKeyedOperator"/>).
    /// </summary>
    /// <remarks>
    /// An explicit cast is the use itself; an implicit conversion or a truth test has no syntax node of its own, so it
    /// is the use that C# converts or tests (the operation over the same syntax). The name of a member access is never
    /// a use: a local that the state machine lowers to <c>context.x</c> maps both nodes to one source node, and the
    /// access is the one that holds the value.
    /// </remarks>
    public static void FindOperatorScopes(ExpressionSyntax use, SemanticModel model,
        ImmutableArray<TypeKeyedOperator>.Builder into)
    {
        if (use is ParenthesizedExpressionSyntax || use.Parent is MemberAccessExpressionSyntax access &&
            access.Name == use)
        {
            return;
        }

        // The operator is declared in the struct that it converts from or to, so one of them is a generic struct: the
        // check spares the operation of every other expression
        if (!MentionsGenericStruct(use is CastExpressionSyntax operandCast ? operandCast.Expression : use, use, model))
        {
            return;
        }

        if (NameofOperator.Encloses(use, model))
        {
            return;
        }

        var compilation = model.Compilation;
        if (use is CastExpressionSyntax cast &&
            model.GetSymbol(cast) is IMethodSymbol { MethodKind: MethodKind.Conversion } written &&
            AsOperatorScopeStruct(written, compilation) is { } castStruct &&
            model.GetTypeSymbol(cast) is { IsRefLikeType: false } castType)
        {
            into.Add(new TypeKeyedOperator(castStruct, castType));
        }

        if (model.GetSafeOperation(use) is not { } operation)
        {
            return;
        }

        for (var parent = operation.Parent;
             parent is IConversionOperation { IsImplicit: true } conversion && conversion.Syntax == operation.Syntax;
             parent = parent.Parent)
        {
            // C# takes no ref struct as a type argument, so no call can pass it through a scope (CURI0128)
            if (conversion.OperatorMethod is { } method && conversion.Type is { IsRefLikeType: false } type &&
                AsOperatorScopeStruct(method, compilation) is { } converted)
            {
                into.Add(new TypeKeyedOperator(converted, type));
            }
        }

        if (StructTruthOperatorEmitter.FindImplicitTest(operation) is { } test &&
            AsOperatorScopeStruct(test, compilation) is { } tested)
        {
            into.Add(new TypeKeyedOperator(tested, null));
        }
    }

    // Whether the type of the operand, or the type that C# converts the use to, is a generic struct (a lifted operator:
    // the nullable of one)
    private static bool MentionsGenericStruct(ExpressionSyntax operand, ExpressionSyntax use, SemanticModel model)
    {
        return IsGenericStruct(model.GetTypeSymbol(operand)) || IsGenericStruct(model.GetTypeSymbol(use)) ||
               IsGenericStruct(model.GetConvertedTypeSymbol(use));
    }

    private static bool IsGenericStruct(ITypeSymbol? type) =>
        type is not null && (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? type is INamedTypeSymbol { TypeArguments: [{ TypeKind: TypeKind.Struct, } inner] } &&
              inner is INamedTypeSymbol { IsGenericType: true }
            : type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsGenericType: true });

    /// <summary>
    /// Whether a conversion or a truth test of <paramref name="node"/> enters a type-key scope: the expression for
    /// which <see cref="FindOperatorScopes"/> finds one that a call can wrap.
    /// </summary>
    public static bool HasOperatorScope(ExpressionSyntax node, SemanticModel model)
    {
        var scopes = ImmutableArray.CreateBuilder<TypeKeyedOperator>();
        FindOperatorScopes(node, model, scopes);
        return scopes.Count > 0;
    }

    /// <summary>
    /// The closed struct of a conversion or a truth operator, <paramref name="method"/>, whose code may reach a
    /// <c>SharedMemory&lt;T&gt;</c> declaration (<see cref="SharedMemoryReach"/>); otherwise <see langword="null"/>.
    /// </summary>
    public static INamedTypeSymbol? AsOperatorScopeStruct(IMethodSymbol method, Compilation compilation) =>
        AsScopeStruct(method.ContainingType, compilation) is { } closedStruct &&
        SharedMemoryReach.MayReach(method, compilation)
            ? closedStruct
            : null;

    // The closed structs whose members the targets of a deconstruction write, nested tuples and parentheses included:
    // the first one, and the first other one, which no one scope serves together with it
    private static void FindDeconstructionStructs(TupleExpressionSyntax targets, SemanticModel model,
        ref INamedTypeSymbol? first, ref INamedTypeSymbol? other)
    {
        foreach (var argument in targets.Arguments)
        {
            if (other is not null)
            {
                return;
            }

            var target = argument.Expression.UnwrapParentheses();
            if (target is TupleExpressionSyntax nested)
            {
                FindDeconstructionStructs(nested, model, ref first, ref other);
            }
            else if (FindTargetStruct(target, model) is { } closedStruct)
            {
                AddStruct(closedStruct, ref first, ref other);
            }
        }
    }

    /// <summary>
    /// Records <paramref name="closedStruct"/> as the first closed struct of an expression, or as the first other one.
    /// </summary>
    public static void AddStruct(INamedTypeSymbol closedStruct, ref INamedTypeSymbol? first,
        ref INamedTypeSymbol? other)
    {
        if (first is null)
        {
            first = closedStruct;
        }
        else if (other is null && !SymbolEqualityComparer.Default.Equals(first, closedStruct))
        {
            other = closedStruct;
        }
    }

    /// <summary>
    /// Whether <paramref name="expression"/>, a deconstruction, a creation or a <c>with</c>, runs members of two closed
    /// structs (<paramref name="first"/> and <paramref name="other"/>), which no one type-key scope serves: the managed
    /// path runs it without a scope (CURI0128).
    /// </summary>
    public static bool MixesClosedStructs(ExpressionSyntax expression, SemanticModel model,
        [NotNullWhen(true)] out INamedTypeSymbol? first, [NotNullWhen(true)] out INamedTypeSymbol? other)
    {
        first = null;
        other = null;
        if (expression is AssignmentExpressionSyntax { Left: TupleExpressionSyntax targets } &&
            expression.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            FindDeconstructionStructs(targets, model, ref first, ref other);
        }
        else
        {
            TypeKeyedCreations.FindScopeStruct(expression, model, out first, out other);
        }

        return first is not null && other is not null;
    }

    /// <summary>
    /// The closed struct whose type-key scope a use of <paramref name="property"/> needs: its containing type when that
    /// is a generic struct that declares <c>SharedMemory&lt;T&gt;</c> and an accessor of the property may reach a
    /// declaration (<see cref="SharedMemoryReach"/>); otherwise <see langword="null"/>.
    /// </summary>
    public static INamedTypeSymbol? GetScopeStruct(IPropertySymbol property, Compilation compilation) =>
        AsScopeStruct(property.ContainingType, compilation) is { } closedStruct &&
        SharedMemoryReach.MayReach(property, compilation)
            ? closedStruct
            : null;

    /// <summary>
    /// Whether no call can wrap a use of <paramref name="property"/>: it returns a pointer by reference, and C# takes
    /// no pointer as a type argument (CS0306). The managed path runs such a use without a scope (CURI0128).
    /// </summary>
    public static bool HasNoWrap(IPropertySymbol property) =>
        ReturnsReference(property) && property.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer;

    /// <summary>Whether <paramref name="property"/> returns by <c>ref</c> or <c>ref readonly</c>.</summary>
    public static bool ReturnsReference(IPropertySymbol property) =>
        property.ReturnsByRef || property.ReturnsByRefReadonly;

    // A target that returns by reference is wrapped itself, and an auto-property target reaches no declaration: neither
    // needs the scope of the whole deconstruction
    private static INamedTypeSymbol? FindTargetStruct(ExpressionSyntax target, SemanticModel model) =>
        AsAccess(target) is { } access && model.GetSymbol(access) is IPropertySymbol property &&
        !ReturnsReference(property)
            ? GetScopeStruct(property, model.Compilation)
            : null;

    /// <summary>
    /// Whether <paramref name="property"/> is an auto-property declared in source: its accessors run no code, so it
    /// reaches no <c>SharedMemory&lt;T&gt;</c> declaration whichever scope it runs in.
    /// </summary>
    public static bool IsAutoProperty(IPropertySymbol property)
    {
        // The defining declaration of a partial property looks like one; its implementing declaration has the code
        if (property.OriginalDefinition.PartialImplementationPart is not null)
        {
            return false;
        }

        foreach (var syntaxRef in property.OriginalDefinition.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax() is not PropertyDeclarationSyntax
                {
                    ExpressionBody: null,
                    AccessorList: { } accessors
                })
            {
                return false;
            }

            foreach (var accessor in accessors.Accessors)
            {
                if (accessor.Body is not null || accessor.ExpressionBody is not null)
                {
                    return false;
                }
            }
        }

        return property.OriginalDefinition.DeclaringSyntaxReferences.Length > 0;
    }

    /// <summary>
    /// <paramref name="closedStruct"/> when it is a generic struct that declares <c>SharedMemory&lt;T&gt;</c>;
    /// otherwise <see langword="null"/>.
    /// </summary>
    public static INamedTypeSymbol? AsScopeStruct(INamedTypeSymbol? closedStruct, Compilation compilation) =>
        closedStruct is { TypeKind: TypeKind.Struct, IsGenericType: true } &&
        DeclaresSharedMemoryInStruct(closedStruct, compilation)
            ? closedStruct
            : null;

    /// <summary>
    /// The member access, element access or binding that <paramref name="use"/> reads or writes: the use itself, the
    /// target of an assignment, or the operand of an increment or a decrement; <see langword="null"/> for any other
    /// expression.
    /// </summary>
    /// <remarks>
    /// A binding (<c>?.Cell</c>, <c>?[i]</c>) is a use only inside a null-conditional access that the managed copy
    /// writes on a pattern variable (<c>ManagedConditionalAccess.NeedsReceiverVariable</c>), which asks for the uses
    /// whose target starts with one: the scope then wraps the use on the variable, where a binding could not stand.
    /// </remarks>
    public static ExpressionSyntax? GetAccessTarget(ExpressionSyntax use) =>
        use switch
        {
            MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or MemberBindingExpressionSyntax
                or ElementBindingExpressionSyntax => use,
            AssignmentExpressionSyntax assignment => AsAccess(assignment.Left.UnwrapParentheses()),
            PrefixUnaryExpressionSyntax unary when IsIncrementOrDecrement(unary.Kind()) =>
                AsAccess(unary.Operand.UnwrapParentheses()),
            PostfixUnaryExpressionSyntax unary when IsIncrementOrDecrement(unary.Kind()) =>
                AsAccess(unary.Operand.UnwrapParentheses()),
            _ => null
        };

    private static ExpressionSyntax? AsAccess(ExpressionSyntax target) =>
        target is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or MemberBindingExpressionSyntax
            or ElementBindingExpressionSyntax
            ? target
            : null;

    /// <summary>
    /// The property or indexer that <paramref name="use"/> reads or writes (<see cref="GetAccessTarget"/>).
    /// </summary>
    public static IPropertySymbol? GetUsedProperty(ExpressionSyntax use, SemanticModel model) =>
        GetAccessTarget(use) is { } target ? model.GetSymbol(target) as IPropertySymbol : null;

    private static bool IsWrappable(ExpressionSyntax use, IPropertySymbol property)
    {
        var isAccess = use is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax
            or MemberBindingExpressionSyntax or ElementBindingExpressionSyntax;
        if (ReturnsReference(property))
        {
            // The wrapped access is a variable: an assignment, an increment or a ref argument takes it as one
            return isAccess && !HasNoWrap(property);
        }

        // A target is wrapped through its assignment, increment or deconstruction. An assignment inside an object
        // initializer is a member initializer, not an expression: the creation is wrapped
        return isAccess
            ? !PropertyAccessorCall.IsAssignmentTarget(use)
            : use.Parent is not InitializerExpressionSyntax;
    }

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
