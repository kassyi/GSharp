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
/// value, or a <c>foreach</c> over it. A device function that receives the parameter, a slice of it, a
/// <c>MemoryMarshal</c> or <c>Unsafe</c> call on it and a pattern over it are escapes, as the callee and the view that
/// it returns are not followed.
/// </remarks>
internal static class ParameterPointerEscape
{
    /// <summary>
    /// Whether <paramref name="parameter"/> of a kernel escapes (see the type remarks). Without a semantic model of
    /// the kernel's syntax tree, or without the kernel's source, every parameter escapes.
    /// </summary>
    public static bool Escapes(IParameterSymbol parameter, SemanticModel? model)
    {
        if (model is null || parameter.ContainingSymbol is not IMethodSymbol method ||
            method.DeclaringSyntaxReferences.IsEmpty)
        {
            return true;
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            // A part of a partial method in another tree is not read by this model
            if (reference.SyntaxTree != model.SyntaxTree)
            {
                return true;
            }

            foreach (var node in reference.GetSyntax().DescendantNodes())
            {
                if (node is IdentifierNameSyntax name &&
                    name.Identifier.ValueText == parameter.Name &&
                    IsParameter(name, parameter, model) &&
                    !IsOnlyRead(name, model))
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
                end = member;
            }
            else if (parent is ElementAccessExpressionSyntax element && ReferenceEquals(element.Expression, end))
            {
                end = element;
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
            // The variable is a copy of the element when it is no ref variable
            return loop.Type is not RefTypeSyntax &&
                model.GetDeclaredSymbol(loop) is { } variable &&
                IsPlainValue(variable.Type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));
        }

        if (model.GetTypeInfo(end).Type is not { } type ||
            !IsPlainValue(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)))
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

    // An unmanaged type that holds no pointer, native integer or function pointer: a copy of it cannot reach the memory
    private static bool IsPlainValue(ITypeSymbol type, HashSet<ITypeSymbol> visited)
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

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false, IsConst: false } field &&
                !IsPlainValue(field.Type, visited))
            {
                return false;
            }
        }

        return true;
    }
}
