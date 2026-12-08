namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The arrays that device code may read without a null check because a boundary has already checked them (#1409): the
/// C# nullable annotation of a device function parameter is the contract, and the caller enforces it before the value
/// reaches the code that reads it. A kernel parameter, an array or a struct that holds one, is never proven: the
/// launcher passes a null array, also in a field, as a C# call does.
/// </summary>
/// <remarks>
/// <para>
/// The contract: an array declared non-nullable (<c>T[]</c>,
/// <see cref="Microsoft.CodeAnalysis.NullableAnnotation.NotAnnotated"/>) holds an array. A nullable (<c>T[]?</c>) or
/// oblivious (<c>#nullable disable</c>) one may hold null. A call of a device function checks a non-nullable array
/// argument, or a struct that reaches one through struct fields (<see cref="GetNonNullableArrayFields"/>), once, at the
/// call, when the caller has not proved it (<see cref="NeedsBoundaryCheck"/>). C# throws only when such a null is read;
/// G# throws at the call, earlier, and only for a null in a non-nullable parameter.
/// </para>
/// <para>
/// The proof (<see cref="IsProvenNonNull"/>): an array is non-null when it is a stack array (a local array of a
/// constant size), a device function parameter of that kind that nothing in its method writes, a non-nullable array
/// field of a proven struct, a <c>Gpu.NotNull</c> call (which throws on null), or a local that nothing writes after an
/// initializer that is proven: <c>int[] data = Gpu.NotNull(ctx.Data);</c> proves every later read of <c>data</c>. A
/// proven struct is a by-value struct parameter of a device function that nothing writes, a struct field of a proven
/// struct, or a local that nothing writes after an initializer that is a proven struct. An element of an array is never
/// proven.
/// </para>
/// </remarks>
internal static class NonNullProof
{
    /// <summary>Whether <paramref name="expression"/>, of an array type, cannot be null where it is read.</summary>
    public static bool IsProvenNonNull(ExpressionSyntax expression, SemanticModel model)
    {
        expression = SkipParentheses(expression);

        // A stack array is storage of the thread (a C array on the device), never null (#1543)
        if (StackArrayLocals.IsStackArrayReference(expression, model))
        {
            return true;
        }

        return expression switch
        {
            ConditionalExpressionSyntax conditional =>
                IsProvenNonNull(conditional.WhenTrue, model) && IsProvenNonNull(conditional.WhenFalse, model),
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access =>
                IsProvenField(access, model),
            IdentifierNameSyntax identifier => IsProvenIdentifier(identifier, model),
            InvocationExpressionSyntax invocation => IsNotNullCall(invocation, model),
            _ => false
        };
    }

    /// <summary>
    /// Whether <paramref name="method"/> is <c>Gpu.NotNull</c>, which throws instead of returning null.
    /// </summary>
    internal static bool IsNotNullMethod(IMethodSymbol method) =>
        GpuMacroClassifier.Classify(method).Kind == GpuMacroKind.NotNull;

    // Gpu.NotNull(a): the call throws instead of returning null
    private static bool IsNotNullCall(InvocationExpressionSyntax invocation, SemanticModel model) =>
        model.GetSymbol(invocation) is IMethodSymbol method && IsNotNullMethod(method);

    /// <summary>Whether <paramref name="field"/> is an instance non-nullable array field of a struct.</summary>
    internal static bool IsProvenFieldSymbol(IFieldSymbol field) =>
        field is { IsStatic: false, ContainingType.IsValueType: true } &&
        IsNonNullableArray(field.Type, field.NullableAnnotation);

    // s.Data: a non-nullable array field of a proven struct
    private static bool IsProvenField(MemberAccessExpressionSyntax access, SemanticModel model) =>
        model.GetSymbol(access) is IFieldSymbol field &&
        IsProvenFieldSymbol(field) &&
        IsProvenStruct(access.Expression, model);

    // A non-nullable array parameter that the launch or the call checked, or an unwritten local with a proven
    // initializer
    private static bool IsProvenIdentifier(IdentifierNameSyntax identifier, SemanticModel model) =>
        model.GetSymbol(identifier) switch
        {
            IParameterSymbol parameter => IsNonNullableArray(parameter.Type, parameter.NullableAnnotation) &&
                                          IsCheckedParameter(parameter, model.Compilation),
            ILocalSymbol local => IsUnwrittenLocal(local, model.Compilation, out var initializer,
                                      out var initializerModel) &&
                                  IsProvenNonNull(initializer, initializerModel),
            _ => false
        };

    /// <summary>
    /// Whether <paramref name="expression"/>, of a struct type, holds an array in every non-nullable array field it
    /// reaches through struct fields.
    /// </summary>
    public static bool IsProvenStruct(ExpressionSyntax expression, SemanticModel model)
    {
        expression = SkipParentheses(expression);
        switch (expression)
        {
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                return model.GetSymbol(access) is IFieldSymbol field &&
                       IsProvenStructFieldSymbol(field) &&
                       IsProvenStruct(access.Expression, model);
            case IdentifierNameSyntax identifier:
                return model.GetSymbol(identifier) switch
                {
                    IParameterSymbol { Type.IsValueType: true } parameter =>
                        IsCheckedParameter(parameter, model.Compilation),
                    ILocalSymbol { Type.IsValueType: true } local =>
                        IsUnwrittenLocal(local, model.Compilation, out var initializer, out var initializerModel) &&
                        IsProvenStruct(initializer, initializerModel),
                    _ => false
                };
            default:
                return false;
        }
    }

    /// <summary>Whether <paramref name="field"/> is an instance struct field of a struct.</summary>
    internal static bool IsProvenStructFieldSymbol(IFieldSymbol field) =>
        field is { IsStatic: false, ContainingType.IsValueType: true, Type.IsValueType: true };

    /// <summary>The GSH0003 text for a method group of a device function whose calls check their arguments.</summary>
    public const string PassedAsDelegate =
        "a [GpuDeviceFunction] with a non-nullable array parameter (or a struct parameter that holds one) passed as a delegate";

    /// <summary>Whether <paramref name="type"/> with <paramref name="annotation"/> is a non-nullable array.</summary>
    public static bool IsNonNullableArray(ITypeSymbol type, NullableAnnotation annotation) =>
        type is IArrayTypeSymbol && annotation == NullableAnnotation.NotAnnotated;

    /// <summary>
    /// The non-nullable array fields that a value of <paramref name="type"/> reaches through struct fields, each as the
    /// chain of fields from the value (empty for a type that is not a struct or has none).
    /// </summary>
    public static ImmutableArray<ImmutableArray<IFieldSymbol>> GetNonNullableArrayFields(ITypeSymbol type)
    {
        var paths = ImmutableArray.CreateBuilder<ImmutableArray<IFieldSymbol>>();
        CollectFields(type, ImmutableArray<IFieldSymbol>.Empty, paths, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));
        return paths.ToImmutable();
    }

    private static void CollectFields(ITypeSymbol type, ImmutableArray<IFieldSymbol> prefix,
        ImmutableArray<ImmutableArray<IFieldSymbol>>.Builder paths, HashSet<ITypeSymbol> visiting)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Struct } structType ||
            structType.ContainingNamespace.IsSystemOrNumerics() ||
            GrowingGenericStructs.IsLargerConstruction(structType, visiting) ||
            !visiting.Add(structType))
        {
            return;
        }

        foreach (var member in structType.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false, IsConst: false } field)
            {
                AddFieldPath(field, prefix, paths, visiting);
            }
        }

        visiting.Remove(structType);
    }

    // A non-nullable array field ends a path; a struct field is followed into its own fields
    private static void AddFieldPath(IFieldSymbol field, ImmutableArray<IFieldSymbol> prefix,
        ImmutableArray<ImmutableArray<IFieldSymbol>>.Builder paths, HashSet<ITypeSymbol> visiting)
    {
        if (IsNonNullableArray(field.Type, field.NullableAnnotation))
        {
            paths.Add(prefix.Add(field));
        }
        else if (field.Type.IsValueType)
        {
            CollectFields(field.Type, prefix.Add(field), paths, visiting);
        }
    }

    /// <summary>
    /// Whether an argument for <paramref name="parameter"/> of a device function is checked at the call: a by-value
    /// non-nullable array, or a by-value struct that reaches a non-nullable array field. A StackLinq query is not
    /// checked: its device form has no such field, and a null source fails where the query starts.
    /// </summary>
    public static bool NeedsBoundaryCheck(IParameterSymbol parameter) =>
        parameter.RefKind == RefKind.None &&
        (IsNonNullableArray(parameter.Type, parameter.NullableAnnotation) ||
         (parameter.Type.IsValueType && !StackLinqSymbols.IsStackLinqType(parameter.Type) &&
          GetNonNullableArrayFields(parameter.Type).Length > 0));

    /// <summary>Whether a call of <paramref name="method"/> checks some of its arguments (<see cref="NeedsBoundaryCheck"/>).</summary>
    public static bool ChecksArguments(IMethodSymbol method)
    {
        foreach (var parameter in method.Parameters)
        {
            if (NeedsBoundaryCheck(parameter))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="parameter"/> is a by-value parameter without a default value of an emitted device
    /// function that nothing in its method writes.
    /// </summary>
    internal static bool IsCheckedParameter(IParameterSymbol parameter, Compilation compilation)
    {
        // A parameter with a default value takes it when the call omits the argument, unchecked
        if (parameter is not
            {
                RefKind: RefKind.None,
                HasExplicitDefaultValue: false,
                ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Ordinary } method
            } ||
            (!method.IsStatic && method.ContainingType is not { IsValueType: true }))
        {
            return false;
        }

        return !method.HasAttribute(KnownAttributes.GpuKernel) &&
               method.OriginalDefinition.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
               !method.IsExtensionMethod &&
               !VariableWrites.IsWritten(parameter, compilation);
    }

    /// <summary>
    /// Whether <paramref name="local"/> is a by-value non-const local that nothing in its method writes.
    /// </summary>
    internal static bool IsUnwrittenLocalSymbol(ILocalSymbol local, Compilation compilation) =>
        local is { IsRef: false, IsConst: false } && !VariableWrites.IsWritten(local, compilation);

    // A local that nothing writes after its declaration, with the initializer it was declared with
    internal static bool IsUnwrittenLocal(ILocalSymbol local, Compilation compilation,
        [NotNullWhen(true)] out ExpressionSyntax? initializer, [NotNullWhen(true)] out SemanticModel? initializerModel)
    {
        initializer = null;
        initializerModel = null;
        if (local is not { IsRef: false, IsConst: false } ||
            local.DeclaringSyntaxReferences is not [var reference] ||
            reference.GetSyntax() is not VariableDeclaratorSyntax { Initializer.Value: { } value } ||
            !IsUnwrittenLocalSymbol(local, compilation))
        {
            return false;
        }

        initializer = value;
        initializerModel = compilation.GetCachedSemanticModel(value.SyntaxTree);
        return true;
    }

    // Parentheses, and the null-forgiving operator, which has no run-time meaning (a! is proven when a is)
    private static ExpressionSyntax SkipParentheses(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    break;
                case PostfixUnaryExpressionSyntax suppressed
                    when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expression = suppressed.Operand;
                    break;
                default:
                    return expression;
            }
        }
    }
}
