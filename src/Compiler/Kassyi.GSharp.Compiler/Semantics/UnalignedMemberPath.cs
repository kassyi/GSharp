using Kassyi.GSharp.Compiler.Layout;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The part of a location (<c>p[i].In.I</c>) that C++ cannot refer to directly: a field that sits at an offset that its
/// own type's alignment does not divide, because <c>[StructLayout(Pack = n)]</c> lowered the alignment of the struct
/// that holds it. A reference to such a field is read and written with instructions of the type's natural alignment,
/// which is CUDA error 716 (misaligned address); a reference to the aligned struct around it is safe, and the field is
/// then selected from it (<c>seq.I</c>), which the compiler reads and writes with the alignment of the packed struct.
/// </summary>
/// <param name="Base">The expression outside the outermost such field: the aligned struct that holds it.</param>
/// <param name="Members">The fields from <paramref name="Base"/> to the end of the location, outermost first.</param>
internal readonly record struct UnalignedMemberPath(ExpressionSyntax Base, ImmutableArray<IFieldSymbol> Members)
{
    /// <summary>
    /// Whether <paramref name="location"/> names a field whose effective alignment in its struct is lower than the
    /// natural alignment of its type, at any level of a chain of fields, under <paramref name="dialect"/> (the layouts
    /// differ per dialect: a CUDA <c>float2</c> is 8-byte aligned, the C++ one 4). A chain that starts at a
    /// <c>ref</c>, <c>out</c> or <c>in</c> variable is not looked at: the C++ side of those is a pointer, and the
    /// reference that a call receives is the caller's concern.
    /// </summary>
    public static bool TryFind(ExpressionSyntax location, SemanticModel model, ITranspilerDialect dialect,
        out UnalignedMemberPath path)
    {
        path = default;
        var chain = new List<(MemberAccessExpressionSyntax Access, IFieldSymbol Field, bool IsUnaligned)>();
        var current = location.UnwrapParentheses();
        while (current is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access &&
               model.GetSymbol(access) is IFieldSymbol { IsStatic: false } field &&
               model.GetTypeSymbol(access.Expression) is INamedTypeSymbol { TypeKind: TypeKind.Struct } owner)
        {
            chain.Add((access, field, IsUnaligned(owner, field, dialect)));
            current = access.Expression.UnwrapParentheses();
        }

        // The outermost unaligned field is the last one found; everything outside it is aligned
        var outermost = chain.FindLastIndex(static link => link.IsUnaligned);
        if (outermost < 0 || StartsAtReference(chain[outermost].Access.Expression, model))
        {
            return false;
        }

        var members = ImmutableArray.CreateBuilder<IFieldSymbol>(outermost + 1);
        for (var i = outermost; i >= 0; i--)
        {
            members.Add(chain[i].Field);
        }

        path = new UnalignedMemberPath(chain[outermost].Access.Expression, members.ToImmutable());
        return true;
    }

    // The effective alignment in the owner's layout (lowered by Pack, kept for a CUDA vector) against the natural
    // alignment of the field's type
    private static bool IsUnaligned(INamedTypeSymbol owner, IFieldSymbol field, ITranspilerDialect dialect)
    {
        foreach (var laidOut in TypeLayoutCalculator.GetStructLayout(owner, dialect).DeviceFields)
        {
            if (SymbolEqualityComparer.Default.Equals(laidOut.Member.StorageField, field))
            {
                return laidOut.Layout.Alignment <
                       TypeLayoutCalculator.GetDeviceLayout(laidOut.Member.Type, dialect).Alignment;
            }
        }

        return false;
    }

    // The root of the base expression is a ref, out or in variable (a pointer in C++)
    private static bool StartsAtReference(ExpressionSyntax baseExpression, SemanticModel model)
    {
        var root = baseExpression.UnwrapParentheses();
        while (root is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax)
        {
            root = root switch
            {
                MemberAccessExpressionSyntax member => member.Expression.UnwrapParentheses(),
                ElementAccessExpressionSyntax element => element.Expression.UnwrapParentheses(),
                _ => root
            };
        }

        return model.GetSymbol(root) switch
        {
            IParameterSymbol parameter => parameter.RefKind != RefKind.None,
            ILocalSymbol local => local.RefKind != RefKind.None,
            _ => false
        };
    }
}
