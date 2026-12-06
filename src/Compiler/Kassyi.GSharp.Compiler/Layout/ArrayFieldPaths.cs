namespace Kassyi.GSharp.Compiler.Layout;

/// <summary>
/// The fields of a user struct, at any depth of struct fields, that a caller can pass as a <c>ref</c> argument of a
/// given array type beside the struct itself (<c>Launch(ref s, ref s.Inner.Items)</c>): C# then has one variable for the
/// field and the parameter, so the device must see one place for both.
/// </summary>
/// <remarks>
/// Only mutable instance fields declared as fields count (a property or a readonly field is no variable a caller can
/// pass by ref), walked through fields of user struct
/// types, not through arrays, <c>Nullable&lt;T&gt;</c> (its value is a copy) or inline arrays. A field must be
/// accessible from the kernel's assembly, where the launcher names it. The paths are spelled as C# member accesses
/// (<c>Inner.Items</c>), which name the same field in the host struct and in its native shadow struct.
/// </remarks>
internal static class ArrayFieldPaths
{
    /// <summary>The paths of the fields of <paramref name="structType"/> whose type is <paramref name="fieldType"/>.</summary>
    /// <param name="structType">The struct a <c>ref</c> parameter takes.</param>
    /// <param name="fieldType">The type of a <c>ref</c> array parameter beside it.</param>
    /// <param name="assembly">The assembly of the kernel, which the launcher is generated into.</param>
    public static ImmutableArray<string> Find(ITypeSymbol structType, ITypeSymbol fieldType, IAssemblySymbol assembly)
    {
        if (structType is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named ||
            !TypeLayoutCalculator.IsUserStruct(named))
        {
            return [];
        }

        var paths = ImmutableArray.CreateBuilder<string>();
        Collect(named, fieldType, assembly, prefix: "", paths, depth: 0);
        return paths.ToImmutable();
    }

    // [WHY] A struct cannot hold itself by value (CS0523), so the walk ends; the depth bound only guards a malformed
    // compilation
    private static void Collect(INamedTypeSymbol structType, ITypeSymbol fieldType, IAssemblySymbol assembly,
        string prefix, ImmutableArray<string>.Builder paths, int depth)
    {
        if (depth > 16)
        {
            return;
        }

        foreach (var member in StructAbiMembers.Get(structType))
        {
            // A readonly field is no variable a caller can pass by ref, and neither is a field below one
            if (member is not { Kind: StructAbiMemberKind.Field, Symbol: IFieldSymbol { IsReadOnly: false } field } ||
                !IsAccessible(field, assembly))
            {
                continue;
            }

            var path = prefix + member.Name.ToCSharpIdentifier();
            if (SymbolEqualityComparer.Default.Equals(member.Type, fieldType))
            {
                paths.Add(path);
                continue;
            }

            if (member.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct } nested &&
                nested.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T &&
                TypeLayoutCalculator.IsUserStruct(nested))
            {
                Collect(nested, fieldType, assembly, path + ".", paths, depth + 1);
            }
        }
    }

    private static bool IsAccessible(IFieldSymbol field, IAssemblySymbol assembly) =>
        field.DeclaredAccessibility switch
        {
            Accessibility.Public => true,
            Accessibility.Internal or Accessibility.ProtectedOrInternal =>
                SymbolEqualityComparer.Default.Equals(field.ContainingAssembly, assembly),
            _ => false
        };
}
