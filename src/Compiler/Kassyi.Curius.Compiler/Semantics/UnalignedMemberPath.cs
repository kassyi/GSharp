using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The part of a location (<c>p[i].In.I</c>) that C++ cannot refer to directly: a field that sits at an offset that its
/// own type's alignment does not divide, because <c>[StructLayout(Pack = n)]</c> lowered the alignment of the struct
/// that holds it. A reference to such a field is read and written with instructions of the type's natural alignment,
/// which is CUDA error 716 (misaligned address); a reference to the aligned struct around it is safe, and the field is
/// then selected from it (<c>seq.I</c>), which the compiler reads and writes with the alignment of the packed struct.
/// </summary>
/// <param name="Base">
/// The expression outside the outermost such field: the aligned struct that holds it; <see langword="null"/> when that
/// struct is <c>this</c>, written as <c>this.I</c> or as the bare name <c>I</c> in a struct constructor or instance member.
/// </param>
/// <param name="Members">
/// The fields and auto-properties from <paramref name="Base"/> to the end of the location, outermost first.
/// </param>
internal readonly record struct UnalignedMemberPath(ExpressionSyntax? Base, ImmutableArray<ISymbol> Members)
{
    /// <summary>
    /// Whether <paramref name="location"/> names a field whose effective alignment in its struct is lower than the
    /// natural alignment of its type, at any level of a chain of fields, under <paramref name="dialect"/> (the layouts
    /// differ per dialect: a CUDA <c>float2</c> is 8-byte aligned, the C++ one 4). A member is a field or an
    /// auto-property of the native layout. A chain that starts at a <c>ref</c>, <c>out</c> or <c>in</c> variable counts
    /// as well: the struct that it points to is the aligned base to bind.
    /// </summary>
    public static bool TryFind(ExpressionSyntax location, SemanticModel model, ITranspilerDialect dialect,
        out UnalignedMemberPath path)
    {
        path = default;
        // Each link: the expression that holds the field (null for the bare name of a field of this), the field, whether
        // its offset is unaligned for its type
        var chain = new (ExpressionSyntax? Holder, ISymbol Member, bool IsUnaligned)[CountMaxLinks(location)];
        var length = 0;
        // The outermost unaligned field is the last one found; everything outside it is aligned
        var outermost = -1;
        var current = location.UnwrapParenthesesAndNullForgiving();
        while (true)
        {
            if (current is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access &&
                model.GetSymbol(access) is { } field && IsInstanceMember(field) &&
                GetHolderType(access, field, model) is INamedTypeSymbol { TypeKind: TypeKind.Struct } owner)
            {
                var unaligned = IsUnaligned(owner, field, dialect);
                chain[length] = (access.Expression, field, unaligned);
                if (unaligned)
                {
                    outermost = length;
                }

                length++;
                current = access.Expression.UnwrapParenthesesAndNullForgiving();
            }
            else if (current is IdentifierNameSyntax &&
                     model.GetSymbol(current) is { } selfField && IsInstanceMember(selfField) &&
                     selfField.ContainingType is { TypeKind: TypeKind.Struct } selfOwner)
            {
                // A field of this, named without this
                var unaligned = IsUnaligned(selfOwner, selfField, dialect);
                chain[length] = (null, selfField, unaligned);
                if (unaligned)
                {
                    outermost = length;
                }

                break;
            }
            else
            {
                break;
            }
        }

        if (outermost < 0)
        {
            return false;
        }

        var holder = chain[outermost].Holder?.UnwrapParenthesesAndNullForgiving();
        if (holder is ThisExpressionSyntax)
        {
            holder = null;
        }

        var members = ImmutableArray.CreateBuilder<ISymbol>(outermost + 1);
        for (var i = outermost; i >= 0; i--)
        {
            members.Add(chain[i].Member);
        }

        path = new UnalignedMemberPath(holder, members.ToImmutable());
        return true;
    }

    // One link at most per member access of the location, and one for the bare name at its end
    private static int CountMaxLinks(ExpressionSyntax location)
    {
        var count = 1;
        for (var node = location.UnwrapParenthesesAndNullForgiving();
             node is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access;
             node = access.Expression.UnwrapParenthesesAndNullForgiving())
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Whether <paramref name="location"/> lies at an offset its alignment does not divide: <see cref="TryFind"/> finds a
    /// path, or a link of its chain of fields selected through a pointer (<c>p-&gt;Inner</c>, <c>p-&gt;Inner.X</c>) is
    /// such a field. A chain through a pointer is no path, as no aligned struct around it can be named, but its location
    /// is unaligned all the same.
    /// </summary>
    public static bool LiesUnaligned(ExpressionSyntax location, SemanticModel model, ITranspilerDialect dialect)
    {
        if (TryFind(location, model, dialect, out _))
        {
            return true;
        }

        var current = location.UnwrapParenthesesAndNullForgiving();
        while (current is MemberAccessExpressionSyntax access && model.GetSymbol(access) is { } field &&
               IsInstanceMember(field))
        {
            var holderType = GetHolderType(access, field, model);
            var owner = access.IsKind(SyntaxKind.PointerMemberAccessExpression)
                ? (holderType as IPointerTypeSymbol)?.PointedAtType
                : holderType;
            if (owner is not INamedTypeSymbol { TypeKind: TypeKind.Struct } ownerStruct)
            {
                return false;
            }

            if (IsUnaligned(ownerStruct, field, dialect))
            {
                return true;
            }

            current = access.Expression.UnwrapParenthesesAndNullForgiving();
        }

        return false;
    }

    // [WHY] The value of a null-conditional access (q?.Inner.Twice on a Nullable) has no type in the model: the field
    // tells its struct
    private static ITypeSymbol? GetHolderType(MemberAccessExpressionSyntax access, ISymbol field,
        SemanticModel model) =>
        ConditionalReceiverValue.Is(access.Expression)
            ? field.ContainingType
            : model.GetTypeSymbol(access.Expression);

    // The effective alignment in the owner's layout (lowered by Pack, kept for a CUDA vector) against the natural
    // alignment of the field's type
    private static bool IsUnaligned(INamedTypeSymbol owner, ISymbol member, ITranspilerDialect dialect)
    {
        foreach (var laidOut in TypeLayoutCalculator.GetStructLayout(owner, dialect).DeviceFields)
        {
            if (SymbolEqualityComparer.Default.Equals(laidOut.Member.StorageField, member) ||
                SymbolEqualityComparer.Default.Equals(laidOut.Member.Symbol, member))
            {
                return laidOut.Layout.Alignment <
                       TypeLayoutCalculator.GetDeviceLayout(laidOut.Member.Type, dialect).Alignment;
            }
        }

        return false;
    }

    // A field or an auto-property of a struct: a member of its native layout, selected by name. A property with an
    // accessor of its own is a call, which a member name cannot express: the location is not a path. The accessor then
    // runs with the address of the struct as it lies, which is a misaligned address when the struct sits at an odd
    // offset of a packed struct (the same as any member function called on such a struct). A ref field is not one
    // either: the packing places the reference; where the struct it refers to lies is decided where the ref was taken,
    // which may be an unaligned member as well (left to #877)
    private static bool IsInstanceMember(ISymbol symbol) => symbol switch
    {
        IFieldSymbol { IsStatic: false, IsConst: false, RefKind: RefKind.None } => true,
        IPropertySymbol { IsStatic: false, IsIndexer: false } property => StructAbiMembers.IsAutoProperty(property),
        _ => false,
    };
}
