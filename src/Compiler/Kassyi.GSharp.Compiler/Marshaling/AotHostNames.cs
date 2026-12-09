namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// The single source of the names that the generated host C# uses for the native shadow structs, their marshaling
/// methods. The side that declares a name and the side that refers to it both go through this module, so a change to a
/// naming rule happens in one place. The names of the module of an assembly are in <see cref="AotModuleNames"/>.
/// </summary>
internal static class AotHostNames
{
    /// <summary>The class that declares the native shadow structs and their marshaling methods.</summary>
    public const string AotContextsClassName = "AotContexts";

    /// <summary>The prefix of the method that copies a host struct to its native shadow struct.</summary>
    public const string MarshalMethodPrefix = "Marshal_";

    /// <summary>The prefix of the method that copies a native shadow struct back to its host struct.</summary>
    public const string UnmarshalMethodPrefix = "Unmarshal_";

    /// <summary>
    /// The prefix of the method that copies device writes back into the arrays held by an <c>in</c> struct parameter.
    /// </summary>
    public const string UnmarshalArraysMethodPrefix = "UnmarshalArrays_";

    /// <summary>
    /// The prefix of the CPU method that replaces each array a host struct holds with a copy, for a kernel argument whose
    /// writes the device never sends back.
    /// </summary>
    public const string CopyArraysMethodPrefix = "CopyArrays_";

    /// <summary>
    /// The prefix of the CPU methods that tell whether a host struct, or any element of a span of it, holds a given array
    /// in an array field at any depth.
    /// </summary>
    public const string HoldsArrayMethodPrefix = "HoldsArray_";

    /// <summary>
    /// The prefix of the methods that add the arrays a host struct holds in its fields, at any depth, to the arrays
    /// that the launcher compares by address with its other arguments.
    /// </summary>
    public const string AliasHeldArraysMethodPrefix = "AliasHeldArrays_";

    private const string ContextSuffix = "Context";

    /// <summary>
    /// Returns the <c>global::</c>-qualified name of the host wrapper class that <see cref="WrapperEmitter"/> emits for
    /// <paramref name="kernelClass"/> (<c>global::&lt;namespace&gt;.&lt;name&gt;</c>).
    /// </summary>
    public static string GetHostClassQualifiedName(INamedTypeSymbol kernelClass) =>
        kernelClass.GetFullyQualifiedCsharpName();

    /// <summary>
    /// Appends the C# path of the native shadow struct of <paramref name="symbol"/>:
    /// <c>AotContexts.{Name}</c> (or <c>global::...{KernelClass}.AotContexts.{Name}</c> when <paramref name="kernelClass"/>
    /// is given), or <c>{parent path}.{Name}</c> for a struct nested in a custom struct.
    /// </summary>
    public static ref readonly SourceWriter AppendAotStructPath(this in SourceWriter writer, ISymbol symbol,
        INamedTypeSymbol? kernelClass)
    {
        if (GetEnclosingCustomStruct(symbol) is { } parentType)
        {
            writer.AppendAotStructPath(parentType, kernelClass);
            writer.Append('.');
        }
        else
        {
            AppendAotContextsQualifier(writer, kernelClass);
        }

        writer.Append(GetNativeStructName(symbol));
        return ref writer;
    }

    /// <summary>Appends the path that <see cref="AppendAotStructPath(in SourceWriter, ISymbol, INamedTypeSymbol?)"/> writes within <c>AotContexts</c> itself.</summary>
    public static ref readonly SourceWriter AppendAotStructPath(this in SourceWriter writer, ISymbol symbol) =>
        ref writer.AppendAotStructPath(symbol, kernelClass: null);

    /// <summary>Gets the path that <see cref="AppendAotStructPath(in SourceWriter, ISymbol, INamedTypeSymbol?)"/> writes.</summary>
    public static string GetAotStructPath(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendAotStructPath(symbol, kernelClass);
        return writer.ToString();
    }

    /// <summary>Gets the path that <see cref="AppendAotStructPath(in SourceWriter, ISymbol)"/> writes within <c>AotContexts</c> itself.</summary>
    public static string GetAotStructPath(ISymbol symbol) =>
        GetAotStructPath(symbol, kernelClass: null);

    /// <summary>
    /// The name that the native shadow struct of <paramref name="symbol"/> declares: the type name without a trailing
    /// <c>Context</c>, as C# source spells it (<c>@struct</c>), followed by <c>_</c> and the key of each type argument
    /// when the struct or a class around it is constructed (<c>Box&lt;int&gt;</c> is <c>Box_Int32</c>), so that two
    /// constructions of one generic type declare different shadows.
    /// </summary>
    public static string GetNativeStructName(ISymbol symbol)
    {
        if (symbol is ITypeSymbol type &&
            (HostShadowStructs.TryGetNullableValue(type, out _) || type is INamedTypeSymbol { IsTupleType: true }))
        {
            using var keyWriter = new SourceWriter();
            keyWriter.AppendMarshalTypeKey(symbol);
            return keyWriter.ToString();
        }

        var name = TrimContextSuffix(symbol.Name);
        if (symbol is not INamedTypeSymbol named || !HasConstructedArguments(named))
        {
            return name.ToCSharpIdentifier();
        }

        using var writer = new SourceWriter();
        writer.Append(name);
        if (GetEnclosingCustomStruct(named) is null)
        {
            AppendEnclosingTypeArguments(writer, named.ContainingType);
        }

        AppendTypeArgumentKeys(writer, named);
        return writer.ToString();
    }

    // The arguments of the type itself and of the types around it. A custom struct that directly encloses the type is
    // a parent in the path of the native struct, which names it already; one that encloses it through a class is not
    // in the path, so its arguments are part of the name
    private static bool HasConstructedArguments(INamedTypeSymbol named)
    {
        if (named.TypeArguments.Length > 0)
        {
            return true;
        }

        if (GetEnclosingCustomStruct(named) is not null)
        {
            return false;
        }

        for (var level = named.ContainingType; level is not null; level = level.ContainingType)
        {
            if (level.TypeArguments.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    // Outermost first
    private static void AppendEnclosingTypeArguments(SourceWriter writer, INamedTypeSymbol? container)
    {
        if (container is null)
        {
            return;
        }

        AppendEnclosingTypeArguments(writer, container.ContainingType);
        AppendTypeArgumentKeys(writer, container);
    }

    // [WHY] A type argument that is itself constructed names its arity (Pair<Q<int>> is Pair_Q1_Int32, Pair<Q, int> is
    // Pair_Q_Int32), which keeps most constructions of different arities apart. The separator of a nested type is not
    // in the name, so a few shapes still share one: Pair<Holder<int>.Inner, Q> and Pair<Holder<int>, Inner, Q>. GSH0058
    // reports those
    private static void AppendTypeArgumentKeys(SourceWriter writer, INamedTypeSymbol type)
    {
        for (var i = 0; i < type.TypeArguments.Length; i++)
        {
            writer.Append('_');
            AppendKey(writer, type.TypeArguments[i], asArgument: true);
        }
    }

    /// <summary>
    /// The custom structs that enclose <paramref name="structSymbol"/>, outermost first, which the native declaration
    /// reproduces as nested partial structs.
    /// </summary>
    public static Stack<INamedTypeSymbol> GetEnclosingCustomStructs(INamedTypeSymbol structSymbol)
    {
        var parents = new Stack<INamedTypeSymbol>();
        var parent = GetEnclosingCustomStruct(structSymbol);
        while (parent is not null)
        {
            parents.Push(parent);
            parent = GetEnclosingCustomStruct(parent);
        }

        return parents;
    }

    /// <summary>Appends the key of a struct in the marshaling method names: <c>Parent_Child</c> for a nested type.</summary>
    /// <remarks>
    /// A <c>Nullable&lt;T&gt;</c> is keyed <c>__gsharp_nullable_of_{key of T}</c>, which also names its shadow struct.
    /// A constructed type is followed by the key of each type argument (<c>Box_Int32</c>).
    /// </remarks>
    public static ref readonly SourceWriter AppendMarshalTypeKey(this in SourceWriter writer, ISymbol symbol)
    {
        AppendKey(writer, symbol, asArgument: false);
        return ref writer;
    }

    // asArgument: the key is that of a type argument or of something inside one, where a constructed type names its arity
    private static void AppendKey(SourceWriter writer, ISymbol symbol, bool asArgument)
    {
        if (symbol is ITypeSymbol type && HostShadowStructs.TryGetNullableValue(type, out var value))
        {
            writer.Append(GSharpInternalNames.Launcher.NullableShadowPrefix);
            AppendKey(writer, value, asArgument);
            return;
        }

        // [WHY] Every tuple is a ValueTuple: (int, long) and (byte, long, short) need keys of their own, and (int A, int B)
        // the key of (int, int), whose shadow it shares. The element count comes first, so that a nested tuple ends
        // where its count says: ((int, int), int, int) is 3_2_..., ((int, int, int), int) is 2_3_...
        if (symbol is INamedTypeSymbol { IsTupleType: true } tuple)
        {
            var elements = tuple.TupleElements;
            writer.Append($"{GSharpInternalNames.Launcher.TupleShadowPrefix}{elements.Length}_");
            for (var i = 0; i < elements.Length; i++)
            {
                writer.AppendIf(i > 0, "_");
                AppendKey(writer, elements[i].Type, asArgument: true);
            }

            return;
        }

        // [WHY] The name of an array-like type says nothing of its element: Memory<int>? and Memory<float>?, and nested
        // Memory<Memory<T>>?, need keys of their own
        if (symbol is ITypeSymbol arrayLike && arrayLike.TryGetArrayLikeElementType(out var element))
        {
            writer.Append(arrayLike is IArrayTypeSymbol ? "Array" : arrayLike.Name).Append('_');
            AppendKey(writer, element, asArgument);
            return;
        }

        if (symbol.ContainingType is { } parentType)
        {
            AppendKey(writer, parentType, asArgument);
            writer.Append('_');
        }

        writer.Append(symbol.Name);
        if (symbol is INamedTypeSymbol { TypeArguments.Length: > 0 } constructed)
        {
            writer.AppendIf(asArgument, constructed.TypeArguments.Length.ToString());
            AppendTypeArgumentKeys(writer, constructed);
        }
    }

    /// <summary>Appends <c>Marshal_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendMarshalMethodName(this in SourceWriter writer, ISymbol symbol)
    {
        writer.Append(MarshalMethodPrefix).AppendMarshalTypeKey(symbol);
        return ref writer;
    }

    /// <summary>Appends <c>Unmarshal_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendUnmarshalMethodName(this in SourceWriter writer, ISymbol symbol)
    {
        writer.Append(UnmarshalMethodPrefix).AppendMarshalTypeKey(symbol);
        return ref writer;
    }

    /// <summary>Appends <c>UnmarshalArrays_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendUnmarshalArraysMethodName(this in SourceWriter writer,
        ISymbol symbol)
    {
        writer.Append(UnmarshalArraysMethodPrefix).AppendMarshalTypeKey(symbol);
        return ref writer;
    }

    /// <summary>Appends <c>CopyArrays_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendCopyArraysMethodName(this in SourceWriter writer, ISymbol symbol)
    {
        writer.Append(CopyArraysMethodPrefix).AppendMarshalTypeKey(symbol);
        return ref writer;
    }

    /// <summary>Appends <c>HoldsArray_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendHoldsArrayMethodName(this in SourceWriter writer, ISymbol symbol)
    {
        writer.Append(HoldsArrayMethodPrefix).AppendMarshalTypeKey(symbol);
        return ref writer;
    }

    /// <summary>Appends <c>AliasHeldArrays_{key}</c>.</summary>
    public static ref readonly SourceWriter AppendAliasHeldArraysMethodName(this in SourceWriter writer,
        ISymbol symbol)
    {
        writer.Append(AliasHeldArraysMethodPrefix).AppendMarshalTypeKey(symbol);
        return ref writer;
    }

    /// <summary>Gets <c>Marshal_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetMarshalMethodName(ISymbol symbol) => GetName(symbol, MarshalMethodPrefix);

    /// <summary>Gets <c>Unmarshal_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetUnmarshalMethodName(ISymbol symbol) => GetName(symbol, UnmarshalMethodPrefix);

    /// <summary>Gets <c>UnmarshalArrays_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetUnmarshalArraysMethodName(ISymbol symbol) =>
        GetName(symbol, UnmarshalArraysMethodPrefix);

    /// <summary>Gets <c>CopyArrays_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetCopyArraysMethodName(ISymbol symbol) => GetName(symbol, CopyArraysMethodPrefix);

    /// <summary>Gets <c>AliasHeldArrays_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetAliasHeldArraysMethodName(ISymbol symbol) => GetName(symbol, AliasHeldArraysMethodPrefix);

    /// <summary>Gets <c>HoldsArray_{key}</c>, as code inside <c>AotContexts</c> calls it.</summary>
    public static string GetHoldsArrayMethodName(ISymbol symbol) => GetName(symbol, HoldsArrayMethodPrefix);

    private static string GetName(ISymbol symbol, string prefix)
    {
        using var writer = new SourceWriter();
        writer.Append(prefix).AppendMarshalTypeKey(symbol);
        return writer.ToString();
    }

    /// <summary>Appends <c>AotContexts.Marshal_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static ref readonly SourceWriter AppendQualifiedMarshalMethodName(this in SourceWriter writer, ISymbol symbol,
        INamedTypeSymbol? kernelClass)
    {
        AppendAotContextsQualifier(writer, kernelClass).AppendMarshalMethodName(symbol);
        return ref writer;
    }

    /// <summary>Appends <c>AotContexts.Unmarshal_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static ref readonly SourceWriter AppendQualifiedUnmarshalMethodName(this in SourceWriter writer, ISymbol symbol,
        INamedTypeSymbol? kernelClass)
    {
        AppendAotContextsQualifier(writer, kernelClass).AppendUnmarshalMethodName(symbol);
        return ref writer;
    }

    /// <summary>
    /// Appends <c>AotContexts.UnmarshalArrays_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the
    /// way a kernel wrapper calls it.
    /// </summary>
    public static ref readonly SourceWriter AppendQualifiedUnmarshalArraysMethodName(this in SourceWriter writer,
        ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        AppendAotContextsQualifier(writer, kernelClass).AppendUnmarshalArraysMethodName(symbol);
        return ref writer;
    }

    /// <summary>Gets <c>AotContexts.CopyArrays_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static string GetQualifiedCopyArraysMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        AppendAotContextsQualifier(writer, kernelClass).AppendCopyArraysMethodName(symbol);
        return writer.ToString();
    }

    /// <summary>
    /// Gets <c>AotContexts.AliasHeldArrays_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way
    /// a kernel wrapper calls it.
    /// </summary>
    public static string GetQualifiedAliasHeldArraysMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        AppendAotContextsQualifier(writer, kernelClass).AppendAliasHeldArraysMethodName(symbol);
        return writer.ToString();
    }

    /// <summary>Gets <c>AotContexts.HoldsArray_{key}</c> (qualified by <paramref name="kernelClass"/> when given), the way a kernel wrapper calls it.</summary>
    public static string GetQualifiedHoldsArrayMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        AppendAotContextsQualifier(writer, kernelClass).AppendHoldsArrayMethodName(symbol);
        return writer.ToString();
    }

    /// <summary>Gets the name that <see cref="AppendQualifiedMarshalMethodName"/> writes.</summary>
    public static string GetQualifiedMarshalMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendQualifiedMarshalMethodName(symbol, kernelClass);
        return writer.ToString();
    }

    /// <summary>Gets the name that <see cref="AppendQualifiedUnmarshalMethodName"/> writes.</summary>
    public static string GetQualifiedUnmarshalMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendQualifiedUnmarshalMethodName(symbol, kernelClass);
        return writer.ToString();
    }

    /// <summary>Gets the name that <see cref="AppendQualifiedUnmarshalArraysMethodName"/> writes.</summary>
    public static string GetQualifiedUnmarshalArraysMethodName(ISymbol symbol, INamedTypeSymbol? kernelClass)
    {
        using var writer = new SourceWriter();
        writer.AppendQualifiedUnmarshalArraysMethodName(symbol, kernelClass);
        return writer.ToString();
    }

    private static ref readonly SourceWriter AppendAotContextsQualifier(in SourceWriter writer,
        INamedTypeSymbol? kernelClass)
    {
        if (kernelClass is not null)
        {
            writer.Append(GetHostClassQualifiedName(kernelClass)).Append('.');
        }

        writer.Append(AotContextsClassName).Append('.');
        return ref writer;
    }

    private static INamedTypeSymbol? GetEnclosingCustomStruct(ISymbol symbol) =>
        symbol.ContainingType is { } parentType && TypeLayoutCalculator.IsUserStruct(parentType) ? parentType : null;

    private static string TrimContextSuffix(string name) =>
        name.EndsWith(ContextSuffix) ? name[..^ContextSuffix.Length] : name;
}
