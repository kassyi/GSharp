
namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>Entry point for discovering user structs and generating their host marshaling infrastructure.</summary>
internal static class StructMarshalingEmitter
{
    /// <summary>The runtime type that the CUDA launcher passes to <c>Marshal_</c> as <c>deviceArrays</c>.</summary>
    internal const string DeviceArrayRegionsType = "global::Kassyi.GSharp.Runtime.Interop.DeviceArrayRegions";
    internal const string CudaArraysParameter = "deviceArrays";
    internal const string CpuArraysParameter = "allocatedPtrs";
    // The Unmarshal_ parameter that holds the arrays of the launch (ILaunchArrayRegions), from which an array field the
    // kernel assigned is resolved (HeldArrayResolution)
    internal const string LaunchArraysParameter = "launchArrays";

    /// <summary>
    /// The arguments after <c>native</c> of a nested <c>Unmarshal_</c> call: <c>launchArrays, hStream</c> in the
    /// overload that resolves the arrays a kernel assigned (<see cref="HeldArrayGate"/>), <c>hStream</c> in the other.
    /// </summary>
    internal static string UnmarshalTail(bool resolves) => resolves ? $"{LaunchArraysParameter}, hStream" : "hStream";
    internal const string MirroredHostParameter = "hostValue";

    /// <summary>Emits the rendered structs of a kernel class (<see cref="RenderStructs"/>).</summary>
    /// <remarks>A struct whose <c>AotContexts</c> name is already taken gets no helpers; GSH0058 reports it.</remarks>
    internal static void WriteStructMarshaling(SourceWriter writer, EquatableArray<StructHostSource> structs, bool isCuda)
    {
        if (structs.Length > 0)
        {
            using var suppression =
                writer.WarningSuppressed(ManagedPointerWarning.Id, ManagedPointerWarning.Description);
            foreach (var s in structs)
            {
                writer.Append(s.GetText(isCuda));
            }
        }
    }

    /// <summary>
    /// Renders the native shadow struct and the marshaling methods of each custom struct of <paramref name="kernel"/>'s
    /// parameters and return type, one per <c>AotContexts</c> name (<see cref="CollectUniqueStructs"/>).
    /// </summary>
    /// <remarks>
    /// The element of an array has CPU text only when the CPU launcher converts it; an Identical element is passed as
    /// the pinned array.
    /// </remarks>
    internal static EquatableArray<StructHostSource> RenderStructs(IMethodSymbol kernel)
    {
        var structTypes = CollectUniqueStructs([kernel], null);
        var cpuStructs = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        kernel.Parameters
            .AsStackEnumerable()
            .Do(
                cpuStructs,
                static (parameter, structs) => CollectParameterStructs(parameter.Type, HostDialects.Cpu, structs)
            );
        CollectReturnStruct(kernel.ReturnType, HostDialects.Cpu, cpuStructs);

        var sources = ImmutableArray.CreateBuilder<StructHostSource>(structTypes.Length);
        var launcherAssembly = kernel.ContainingAssembly;
        var resolves = HeldArrayGate.Resolves(kernel);
        foreach (var s in structTypes)
        {
            var hasCpu = cpuStructs.Contains(s);
            sources.Add(new StructHostSource(
                AotHostNames.GetAotStructPath(s),
                RenderStructForDialect(s, HostDialects.Cuda, launcherAssembly, resolves),
                hasCpu ? RenderStructForDialect(s, HostDialects.Cpu, launcherAssembly, resolves) : string.Empty,
                GeneratedMemberAccessibility.OfShadowed(s).ChooseIn(kernel.ContainingType),
                resolves,
                resolves && hasCpu));
        }

        return sources.MoveToImmutable().AsEquatableArray();
    }

    // [WHY] The overloads that resolve the arrays a kernel assigned come after the others, which every launch whose
    // kernel cannot show such an assignment to its caller calls as before (HeldArrayGate)
    private static string RenderStructForDialect(INamedTypeSymbol s, ITranspilerDialect dialect,
        IAssemblySymbol launcherAssembly, bool resolves)
    {
        if (HostShadowStructs.TryGetNullableValue(s, out _))
        {
            return NullableShadowEmitter.Render(NullableShadowPlan.Create(s, dialect), dialect, resolves);
        }

        var structLayout = TypeLayoutCalculator.GetStructLayout(s, dialect);
        using var writer = new SourceWriter();
        NativeStructEmitter.WriteNativeStructDeclaration(writer, s, structLayout, dialect, launcherAssembly);
        StructMarshalMethodEmitter.WriteMarshalMethod(writer, s, structLayout, dialect, launcherAssembly, resolves);
        StructUnmarshalMethodEmitter.WriteUnmarshalMethod(writer, s, structLayout, dialect, launcherAssembly,
            resolves: false);
        StructUnmarshalMethodEmitter.WriteUnmarshalArraysMethod(writer, s, structLayout, dialect, launcherAssembly,
            resolves: false);
        if (resolves)
        {
            StructUnmarshalMethodEmitter.WriteUnmarshalMethod(writer, s, structLayout, dialect, launcherAssembly,
                resolves: true);
            StructUnmarshalMethodEmitter.WriteUnmarshalArraysMethod(writer, s, structLayout, dialect, launcherAssembly,
                resolves: true);
        }

        StructArrayHelperEmitter.WriteAliasHeldArraysMethod(writer, s, structLayout, dialect, launcherAssembly);
        if (!dialect.IsCuda)
        {
            StructArrayHelperEmitter.WriteCopyArraysMethod(writer, s, structLayout, launcherAssembly);
            StructArrayHelperEmitter.WriteHoldsArrayMethods(writer, s, structLayout, launcherAssembly);
        }

        return writer.ToString();
    }

    /// <summary>
    /// Collects the custom structs of the kernel signatures, one per <c>AotContexts</c> name. A struct that maps to a
    /// name that another struct already has is skipped and, when <paramref name="duplicates"/> is given, recorded.
    /// </summary>
    /// <remarks>
    /// Two constructions of one generic struct (<c>Box&lt;int&gt;</c>, <c>Box&lt;long&gt;</c>) are also duplicates:
    /// the native declaration is not generic, so each construction needs its own layout under the same name.
    /// </remarks>
    internal static ImmutableArray<INamedTypeSymbol> CollectUniqueStructs(IEnumerable<IMethodSymbol> kernels,
        ImmutableArray<(INamedTypeSymbol Kept, INamedTypeSymbol Duplicate, string Name)>.Builder? duplicates)
    {
        var structTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var kernel in kernels)
        {
            kernel.Parameters
                .AsStackEnumerable()
                .Do(structTypes, static (parameter, structs) => CollectParameterStructs(parameter.Type, structs));
            CollectReturnStruct(kernel.ReturnType, HostDialects.Cuda, structTypes);
            CollectReturnStruct(kernel.ReturnType, HostDialects.Cpu, structTypes);
        }

        var byName = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        var unique = ImmutableArray.CreateBuilder<INamedTypeSymbol>(structTypes.Count);
        foreach (var s in structTypes)
        {
            var name = AotHostNames.GetAotStructPath(s);
            if (!byName.TryGetValue(name, out var kept))
            {
                byName.Add(name, s);
                unique.Add(s);
            }
            else
            {
                duplicates?.Add((kept, s, name));
            }
        }

        return unique.ToImmutable();
    }

    // An array-like parameter whose element a launcher (CUDA or CPU) converts goes through the element's shadow
    private static void CollectParameterStructs(ITypeSymbol type, HashSet<INamedTypeSymbol> structs)
    {
        var marshaledType = type.UnwrapNullableArrayLike() ?? type;
        HostShadowStructs.Collect(
            marshaledType.TryGetArrayLikeElementType(out var element) &&
            (KernelParameterShape.IsConvertedOnCuda(element) || KernelParameterShape.IsConverted(element, HostDialects.Cpu))
                ? element
                : marshaledType,
            structs);
    }

    // The same for one dialect: the element of an array that this dialect's launcher converts
    private static void CollectParameterStructs(ITypeSymbol type, ITranspilerDialect dialect,
        HashSet<INamedTypeSymbol> structs)
    {
        var marshaledType = type.UnwrapNullableArrayLike() ?? type;
        HostShadowStructs.Collect(
            marshaledType.TryGetArrayLikeElementType(out var element) && KernelParameterShape.IsConverted(element, dialect)
                ? element
                : marshaledType,
            structs,
            dialect);
    }

    // [WHY] The auto result array of a kernel that returns a user struct or a Nullable<T> is read back like an [Out]
    // array: element by element through Unmarshal_ when it lays out differently on the dialect's device (#704, #961),
    // otherwise as it is
    private static void CollectReturnStruct(ITypeSymbol returnType, ITranspilerDialect dialect,
        HashSet<INamedTypeSymbol> structs)
    {
        if (KernelParameterShape.IsConvertedReturn(returnType, dialect))
        {
            HostShadowStructs.Collect(returnType, structs, dialect);
        }
    }

}
