using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Writes, in front of a kernel entry point, a <c>static_assert</c> of the size, the alignment and the offset of each
/// stored field of each <c>System_ValueTuple&lt;...&gt;</c> that the kernel's parameters and return value carry (nested
/// tuples and <c>Rest</c> included), so that the C++ compiler checks the layout that the launcher's tuple shadow struct is
/// built from (<see cref="TypeLayoutCalculator.GetStructLayout"/>).
/// </summary>
/// <remarks>
/// <c>offsetof</c> is a macro, which cannot take a template argument list with a comma, so each tuple is named once
/// through an alias (<c>__gsharp_tuple_layout_&lt;marshal key&gt;</c>); an alias declared again for the same type, by
/// another kernel of the module, is valid C++.
/// </remarks>
internal static class TupleLayoutAssertEmitter
{
    /// <summary>One tuple type to check: its alias name and its device layout.</summary>
    internal readonly record struct TupleAssert(ITypeSymbol Type, string Alias, StructLayoutInfo Layout);

    /// <summary>
    /// The tuple types that cross the boundary as parameters, elements of array-like parameters, values of a
    /// <c>Nullable</c> or the return value of <paramref name="kernel"/>, and the tuples they hold, each once, inner ones
    /// first.
    /// </summary>
    public static ImmutableArray<TupleAssert> Plan(IMethodSymbol kernel, ITranspilerDialect dialect)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var asserts = ImmutableArray.CreateBuilder<TupleAssert>();
        foreach (var parameter in kernel.Parameters)
        {
            Add(parameter.Type, dialect, seen, asserts);
        }

        Add(kernel.ReturnType, dialect, seen, asserts);
        return asserts.ToImmutable();
    }

    /// <summary>Writes the asserts of <see cref="Plan"/>.</summary>
    // using __gsharp_tuple_layout_<key> = System_ValueTuple<...>;
    // static_assert(sizeof(<alias>)==<size>,"<tuple>: size");
    // static_assert(alignof(<alias>)==<alignment>,"<tuple>: alignment");
    // static_assert(offsetof(<alias>,Item1)==<offset>,"<tuple>.Item1: offset"); ...
    public static void Write(IMethodSymbol kernel, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        foreach (var (type, alias, layout) in Plan(kernel, context.Emitter.Dialect))
        {
            var name = TypeLayoutCalculator.FormatTypeName(type);
            writer.Append($"using {alias} = ");
            context.Emitter.Dialect.AppendType(ref context, type);
            writer.AppendLine(";");
            writer.Append($"static_assert(sizeof({alias})=={layout.Device.Size},\"");
            CppStringLiteral.AppendAsciiMessage(writer, name);
            writer.AppendLine(": size\");");
            writer.Append($"static_assert(alignof({alias})=={layout.Device.Alignment},\"");
            CppStringLiteral.AppendAsciiMessage(writer, name);
            writer.AppendLine(": alignment\");");
            foreach (var field in layout.DeviceFields)
            {
                // Item1 ... Item7, Rest: the field of System_ValueTuple that CppNameResolver spells for the element
                var member = CppNameResolver.Resolve(field.Member.Symbol, field.Member.Name, context.Emitter.Dialect);
                writer.Append($"static_assert(offsetof({alias},").AppendCppName(member);
                writer.Append($")=={field.Offset},\"");
                CppStringLiteral.AppendAsciiMessage(writer, name + "." + member.Name);
                writer.AppendLine(": offset\");");
            }
        }
    }

    private static void Add(ITypeSymbol type, ITranspilerDialect dialect, HashSet<string> seen,
        ImmutableArray<TupleAssert>.Builder asserts)
    {
        var marshaled = type.UnwrapNullableArrayLike() ?? type;
        while (marshaled.TryGetArrayLikeElementType(out var element))
        {
            marshaled = element;
        }

        marshaled = marshaled.UnwrapNullable();
        if (marshaled is not INamedTypeSymbol { IsTupleType: true } tuple ||
            !StructLayoutValidator.HasDeviceRepresentation(tuple, dialect))
        {
            return;
        }

        // The stored fields of a tuple are Item1 to Item7 and Rest, a tuple again when the tuple has eight elements or more
        foreach (var member in StructAbiMembers.Get(tuple))
        {
            Add(member.Type, dialect, seen, asserts);
        }

        using var key = new SourceWriter();
        key.AppendMarshalTypeKey(tuple);
        var keyText = key.ToString();
        if (seen.Add(keyText))
        {
            asserts.Add(new TupleAssert(tuple, GSharpInternalNames.Launcher.TupleLayoutPrefix + keyText,
                TypeLayoutCalculator.GetStructLayout(tuple, dialect)));
        }
    }
}
