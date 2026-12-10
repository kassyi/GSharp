using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Decides whether a kernel can reach the memory of one of its parameters in a way that no read of it explains: through
/// a pointer (<c>fixed</c>, <c>&amp;</c>), a reference (<c>ref</c>, <c>in</c>, <c>out</c>), or a view or value that it
/// passes on or keeps and the analysis does not follow.
/// </summary>
/// <remarks>
/// A read-only argument (<c>ReadOnlySpan&lt;T&gt;</c>, an <c>in</c> struct) is not a promise that the memory is not
/// written: <c>fixed (int* p = span) { p[1] = 99; }</c> is valid C#, and every other argument that overlaps it sees the
/// write. The launcher may copy two read-only arguments apart only when neither of them escapes. The rule is a
/// whitelist, so that a form the analysis does not know is an escape: every use of the parameter must be a chain of
/// element and member accesses that ends in a plain value (an unmanaged type that holds no pointer) which is used as a
/// value, or a <c>foreach</c> over it. A property or indexer with a body, and a <c>GetEnumerator</c>, <c>MoveNext</c> or
/// <c>Current</c> of a <c>foreach</c>, that the user wrote is a call like a device function, and its body may pin the
/// memory and write through the pointer: it is an escape. So are a device function that receives the parameter, a slice
/// of it, a <c>MemoryMarshal</c> or <c>Unsafe</c> call on it and a pattern over it, as the callee and the view that it
/// returns are not followed. Only an auto-property, and a member of <c>System</c>, <c>Microsoft</c> or
/// <c>Kassyi.GSharp</c> (the types that the library owns), are known to do no more than read.
/// </remarks>
internal static class ParameterPointerEscape
{
    /// <summary>
    /// Whether <paramref name="parameter"/> of a kernel escapes (see the type remarks). Without a semantic model, or
    /// without the kernel's source, every parameter escapes.
    /// </summary>
    public static bool Escapes(IParameterSymbol parameter, SemanticModel? model)
    {
        if (model is null || parameter.ContainingSymbol is not IMethodSymbol method)
        {
            return true;
        }

        // The attribute of a partial kernel may be on the defining part, which has no body. The body of the
        // implementing part uses that part's parameters, under the names that it gives them
        if (method.PartialImplementationPart is { } implementation)
        {
            method = implementation;
            parameter = implementation.Parameters[parameter.Ordinal];
        }

        if (method.DeclaringSyntaxReferences.IsEmpty)
        {
            return true;
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            // The implementing part may be in another file than the attributed one
            var treeModel = reference.SyntaxTree == model.SyntaxTree
                ? model
                : model.Compilation.GetSemanticModel(reference.SyntaxTree);

            foreach (var node in reference.GetSyntax().DescendantNodes())
            {
                if (node is IdentifierNameSyntax name &&
                    name.Identifier.ValueText == parameter.Name &&
                    IsParameter(name, parameter, treeModel) &&
                    !IsOnlyRead(name, treeModel))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // An unresolved name counts as the parameter: a wrong "not it" would be a silent miss
    private static bool IsParameter(IdentifierNameSyntax name, IParameterSymbol parameter, SemanticModel model) =>
        model.GetSymbolInfo(name).Symbol is not { } symbol || SymbolEqualityComparer.Default.Equals(symbol, parameter);

    // The use is the start of a chain of element and member accesses (a[i], s.X, bag.Data.Span[i], a.Length) whose end
    // is a plain value that is read, or the expression of a foreach
    private static bool IsOnlyRead(IdentifierNameSyntax name, SemanticModel model)
    {
        SyntaxNode end = name;
        while (true)
        {
            var parent = end.Parent;
            if (parent is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member &&
                ReferenceEquals(member.Expression, end))
            {
                // A property that the user wrote is a call, and its getter may pin and write
                if (!IsPlainMember(model.GetSymbolInfo(member).Symbol))
                {
                    return false;
                }

                end = member;
            }
            else if (parent is ElementAccessExpressionSyntax element && ReferenceEquals(element.Expression, end))
            {
                // An indexer that the user wrote is a call as well
                var indexer = model.GetSymbolInfo(element).Symbol;
                if (indexer is null
                        ? !IsLibraryType(model.GetTypeInfo(element.Expression).Type)
                        : !IsPlainMember(indexer))
                {
                    return false;
                }

                end = element;
            }
            else if (parent is ConditionalAccessExpressionSyntax conditional && ReferenceEquals(conditional.Expression, end))
            {
                // a?.X is not followed
                return false;
            }
            else if (parent is ParenthesizedExpressionSyntax parenthesized)
            {
                end = parenthesized;
            }
            else
            {
                break;
            }
        }

        if (end.Parent is ForEachStatementSyntax loop && ReferenceEquals(loop.Expression, end))
        {
            // The variable is a copy of the element when it is no ref variable; the enumerator that the user wrote is
            // a call, like a property
            var info = model.GetForEachStatementInfo(loop);
            return loop.Type is not RefTypeSyntax &&
                IsPlainMember(info.GetEnumeratorMethod) &&
                IsPlainMember(info.MoveNextMethod) &&
                IsPlainMember(info.CurrentProperty) &&
                IsPlainMember(info.DisposeMethod) &&
                model.GetDeclaredSymbol(loop) is { } variable &&
                IsPlainValue(variable.Type);
        }

        if (model.GetTypeInfo(end).Type is not { } type ||
            !IsPlainValue(type))
        {
            return false;
        }

        return end.Parent switch
        {
            // &a[0], &s.X: the pointer is no value that the analysis follows
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } => false,
            RefExpressionSyntax => false,
            ArgumentSyntax { RefKindKeyword.RawKind: not (int)SyntaxKind.None } => false,
            // A plain argument still takes an element by reference when the parameter is an in parameter
            ArgumentSyntax argument => model.GetOperation(argument) is IArgumentOperation
            {
                Parameter.RefKind: RefKind.None
            },
            _ => true
        };
    }

    // A member whose use only reads: no member at all (an array), a field, an auto-property, or a member of a type that the library
    // owns. A property or indexer with a body, and a method (an enumerator), of the user is a call that may pin and write
    private static bool IsPlainMember(ISymbol? symbol)
    {
        // A field is a read of memory, not a call
        if (symbol is null or IFieldSymbol)
        {
            return true;
        }

        var definition = symbol.OriginalDefinition;
        if (definition.DeclaringSyntaxReferences.IsEmpty)
        {
            return IsLibraryNamespace(definition.ContainingNamespace);
        }

        // A call binds to the defining part of a partial property, which has no body; the implementing part decides
        if (definition is IPropertySymbol { IsPartialDefinition: true } partial)
        {
            definition = partial.PartialImplementationPart ?? partial;
        }

        return definition is IPropertySymbol { IsIndexer: false, IsPartialDefinition: false } property &&
            IsAutoProperty(property);
    }

    private static bool IsLibraryType(ITypeSymbol? type) =>
        type is IArrayTypeSymbol || (type is not null && type.DeclaringSyntaxReferences.IsEmpty &&
            IsLibraryNamespace(type.ContainingNamespace));

    private static bool IsLibraryNamespace(INamespaceSymbol? ns)
    {
        // The outermost namespace, and the one directly inside it
        INamespaceSymbol? outermost = null;
        INamespaceSymbol? inner = null;
        while (ns is { IsGlobalNamespace: false })
        {
            inner = outermost;
            outermost = ns;
            ns = ns.ContainingNamespace;
        }

        return outermost is { Name: "System" or "Microsoft" } ||
            (outermost is { Name: "Kassyi" } && inner is { Name: "GSharp" });
    }

    // { get; set; } without a body: the compiler writes the accessors, which only read and write the backing field
    private static bool IsAutoProperty(IPropertySymbol property)
    {
        if (property.IsAbstract || property.IsVirtual || property.IsOverride || property.IsExtern ||
            property.ContainingType.TypeKind == TypeKind.Interface)
        {
            return false;
        }

        foreach (var reference in property.DeclaringSyntaxReferences)
        {
            switch (reference.GetSyntax())
            {
                // A positional property of a record
                case ParameterSyntax:
                    break;
                case PropertyDeclarationSyntax { ExpressionBody: null, AccessorList: { } accessors }
                    when accessors.Accessors
                        .AsStackEnumerable()
                        .All(static a => a.Body is null && a.ExpressionBody is null):
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    // The deepest nesting of one generic struct that is followed. A struct that holds a larger construction of itself
    // (CS0523: G<T> holds G<G<T>>) never repeats a construction, so a set of the types seen does not end the walk
    private const int MaxNestingOfOneDefinition = 8;

    private static bool IsPlainValue(ITypeSymbol type) =>
        IsPlainValue(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
            new Dictionary<ITypeSymbol, int>(SymbolEqualityComparer.Default));

    // An unmanaged type that holds no pointer, native integer or function pointer: a copy of it cannot reach the memory.
    // A type that nests deeper than MaxNestingOfOneDefinition constructions of one definition is not followed to its end
    // and is no plain value
    private static bool IsPlainValue(ITypeSymbol type, HashSet<ITypeSymbol> visited,
        Dictionary<ITypeSymbol, int> nesting)
    {
        if (type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer ||
            type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr ||
            !type.IsUnmanagedType)
        {
            return false;
        }

        if (type.SpecialType != SpecialType.None || type.TypeKind == TypeKind.Enum || !visited.Add(type))
        {
            return true;
        }

        var definition = type.OriginalDefinition;
        nesting.TryGetValue(definition, out var depth);
        if (depth >= MaxNestingOfOneDefinition)
        {
            return false;
        }

        nesting[definition] = depth + 1;
        try
        {
            foreach (var member in type.GetMembers())
            {
                if (member is IFieldSymbol { IsStatic: false, IsConst: false } field &&
                    !IsPlainValue(field.Type, visited, nesting))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            nesting[definition] = depth;
        }
    }
}
