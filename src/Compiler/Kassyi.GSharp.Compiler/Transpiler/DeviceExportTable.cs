using Kassyi.GSharp.Compiler.Models;
using AttributeNames = Kassyi.GSharp.Compiler.Models.DeviceExportAttributeNames;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The device code export records (<c>[assembly: GpuDeviceExport]</c>) of one referenced assembly, read from its
/// metadata, and the questions a consumer asks about a symbol of another assembly: its record, its C++ name, its flags.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] A symbol of another assembly has no body in this compilation, so the analyses that walk bodies (suspension,
/// dynamic shared memory, effects, grid scope) and the names that need the declaration order (overloads <c>_o{n}</c>)
/// read what the declaring assembly recorded instead (cross-assembly-device-code.md §3.5). The records live in the
/// assembly that declares the symbol, so the table is found from the symbol alone, without the compilation; it is read
/// once per assembly symbol (<see cref="ConditionalWeakTable{TKey, TValue}"/>, as <c>BclIntrinsicMapBuilder</c> does).
/// </para>
/// <para>
/// "Another assembly" is a symbol without a declaration in the compilation (<see cref="IsOutside"/>): a metadata
/// reference, or the source of a referenced compilation in an IDE.
/// </para>
/// </remarks>
internal sealed class DeviceExportTable
{
    private static readonly ConditionalWeakTable<IAssemblySymbol, DeviceExportTable> s_tables = new();

    private static readonly DeviceExportTable s_empty = new("", ImmutableArray<ImportedDeviceRecord>.Empty);

    private readonly Dictionary<string, ImportedDeviceRecord> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImportedDeviceRecord> _byName = new(StringComparer.Ordinal);

    private DeviceExportTable(string assemblyName, ImmutableArray<ImportedDeviceRecord> records)
    {
        AssemblyName = assemblyName;
        Records = records;
        // A constructor is found through its struct (TryFind): a generic struct's constructors share one ID across the
        // constructed structs, whose records differ
        foreach (var imported in records)
        {
            _byId[imported.Record.Id] = imported;
            _byName[imported.Record.Names.CppName] = imported;
            foreach (var name in imported.Record.Names.DefinedNames)
            {
                _byName[name] = imported;
            }
        }
    }

    /// <summary>The name of the assembly.</summary>
    public string AssemblyName { get; }

    /// <summary>The records of the assembly, in the order of its attributes.</summary>
    public ImmutableArray<ImportedDeviceRecord> Records { get; }

    /// <summary>Whether the assembly exports device code at all.</summary>
    public bool HasRecords => !Records.IsEmpty;

    /// <summary>The table of <paramref name="assembly"/>; empty for an assembly that exports nothing.</summary>
    public static DeviceExportTable ForAssembly(IAssemblySymbol? assembly) =>
        assembly == null ? s_empty : s_tables.GetValue(assembly, static a => Read(a));

    /// <summary>
    /// Whether <paramref name="symbol"/> has no declaration in <paramref name="compilation"/>: it comes from a metadata
    /// reference, or from the source of a referenced compilation (an IDE's project reference).
    /// </summary>
    public static bool IsOutside(ISymbol symbol, Compilation compilation) =>
        !symbol.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(compilation, static (reference, c) => c.ContainsSyntaxTree(reference.SyntaxTree));

    // A function that a struct's record defines with the struct: a constructor, a conversion, an operator true or false
    private static bool IsStructMethod(IMethodSymbol method) =>
        method.MethodKind is MethodKind.Constructor or MethodKind.Conversion ||
        StructTruthOperatorEmitter.IsTruthOperator(method);

    /// <summary>
    /// The record of <paramref name="symbol"/> (a device function, a struct, or a struct constructor, conversion or
    /// truth operator) in the assembly that declares it. A constructor's is the record of its struct as constructed
    /// (<c>Box&lt;float&gt;</c>, not <c>Box&lt;int&gt;</c>), when that record lists the constructor
    /// (<see cref="DeviceExportRecord.ExportNames.DefinedIds"/>).
    /// </summary>
    public static bool TryFind(ISymbol symbol, out ImportedDeviceRecord imported)
    {
        if (symbol is IMethodSymbol { ContainingType: { } structType } structMethod && IsStructMethod(structMethod))
        {
            return TryFind(structType, out imported) &&
                   imported.Record.Names.DefinedIds
                       .AsStackEnumerable()
                       .Any(structMethod.OriginalDefinition.GetDocumentationCommentId(),
                           static (id, own) => string.Equals(id, own, StringComparison.Ordinal));
        }

        var definition = symbol is IMethodSymbol method ? (method.ReducedFrom ?? method).OriginalDefinition : symbol.OriginalDefinition;
        var id = (symbol is INamedTypeSymbol type ? type : definition).GetDocumentationCommentId();
        if (id != null && ForAssembly(definition.ContainingAssembly)._byId.TryGetValue(id, out imported))
        {
            return true;
        }

        imported = default;
        return false;
    }

    /// <summary>
    /// Whether any referenced assembly exports a user-defined struct conversion operator.
    /// </summary>
    public static bool HasAnyConversion(Compilation compilation)
    {
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly)
            {
                var table = ForAssembly(assembly);
                foreach (var imported in table.Records)
                {
                    if (imported.Record.Kind == DeviceExportRecord.StructKind)
                    {
                        var structType = DocumentationCommentId.GetFirstSymbolForDeclarationId(imported.Record.Id, compilation) as INamedTypeSymbol;
                        if (structType != null)
                        {
                            if (structType.GetMembers(WellKnownMemberNames.ImplicitConversionName).Length > 0 ||
                                structType.GetMembers(WellKnownMemberNames.ExplicitConversionName).Length > 0)
                            {
                                return true;
                            }
                        }
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The record of a <c>[GpuDeviceFunction]</c> of another assembly than <paramref name="compilation"/>; false for one
    /// of the compilation, or one whose assembly recorded nothing for it.
    /// </summary>
    public static bool TryFindFunction(IMethodSymbol method, Compilation compilation, out ImportedDeviceRecord imported)
    {
        var definition = (method.ReducedFrom ?? method).OriginalDefinition;
        if (definition.HasAttribute(KnownAttributes.GpuDeviceFunction) && IsOutside(definition, compilation) &&
            TryFind(definition, out imported) && imported.Record.Kind == DeviceExportRecord.FunctionKind)
        {
            return true;
        }

        imported = default;
        return false;
    }

    /// <summary>The C++ name that the declaring assembly recorded for a function, struct or constructor of metadata.</summary>
    /// <remarks>
    /// Used for the symbols without any declaration (metadata), whose declaration order (<c>_o{n}</c>) only the records
    /// keep; a referenced compilation's symbols have their declarations and are named as in their own assembly.
    /// </remarks>
    public static bool TryGetRecordedName(ISymbol symbol, [NotNullWhen(true)] out string? cppName)
    {
        cppName = null;
        if (!symbol.DeclaringSyntaxReferences.IsEmpty || !TryFind(symbol, out var imported))
        {
            return false;
        }

        if (symbol is IMethodSymbol structMethod && IsStructMethod(structMethod))
        {
            var id = structMethod.OriginalDefinition.GetDocumentationCommentId();
            var names = imported.Record.Names;
            for (var i = 0; i < names.DefinedIds.Length && i < names.DefinedNames.Length; i++)
            {
                if (string.Equals(names.DefinedIds[i], id, StringComparison.Ordinal))
                {
                    cppName = names.DefinedNames[i];
                    return true;
                }
            }

            return false;
        }

        cppName = imported.Record.Names.CppName;
        return true;
    }

    /// <summary>The record that defines the C++ name <paramref name="cppName"/> (a function, struct or constructor).</summary>
    public bool TryGetByName(string cppName, out ImportedDeviceRecord imported) => _byName.TryGetValue(cppName, out imported);

    /// <summary>
    /// The ID of the declaration that <paramref name="id"/> names, as <see cref="DocumentationCommentId"/> looks it up:
    /// the definition of a constructed struct (<c>T:N.Box{System.Int32}</c> is a construction of <c>T:N.Box`1</c>);
    /// any other ID (a method's braces are its parameter types) as it is.
    /// </summary>
    public static string ToDefinitionId(string id)
    {
        if (!id.StartsWith("T:", StringComparison.Ordinal) || id.IndexOf('{') < 0)
        {
            return id;
        }

        using var definitionId = new SourceWriter();
        var depth = 0;
        var arity = 0;
        foreach (var c in id)
        {
            switch (c)
            {
                case '{':
                    depth++;
                    arity = depth == 1 ? 1 : arity;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                    {
                        definitionId.Append($"`{arity}");
                    }

                    break;
                case ',' when depth == 1:
                    arity++;
                    break;
                default:
                    if (depth == 0)
                    {
                        definitionId.Append(c);
                    }

                    break;
            }
        }

        return definitionId.ToString();
    }

    /// <summary>
    /// Whether <paramref name="compilation"/> declares the path of <paramref name="record"/> itself: its own device code
    /// takes the same C++ name (the names follow the C# path, <see cref="GlobalCppNames"/>).
    /// </summary>
    public static bool IsDeclaredIn(DeviceExportRecord record, Compilation compilation)
    {
        foreach (var symbol in DocumentationCommentId.GetSymbolsForDeclarationId(ToDefinitionId(record.Id), compilation))
        {
            if (!IsOutside(symbol, compilation))
            {
                return true;
            }
        }

        return false;
    }

    private static DeviceExportTable Read(IAssemblySymbol assembly)
    {
        var records = ImmutableArray.CreateBuilder<ImportedDeviceRecord>();
        foreach (var attribute in assembly.GetAttributes())
        {
            if (attribute.AttributeClass is { Name: KnownAttributes.GpuDeviceExport + "Attribute" } attributeClass &&
                attributeClass.ContainingNamespace.IsCoreNamespace() &&
                TryRead(attribute, assembly.Name, out var imported))
            {
                records.Add(imported);
            }
        }

        return records.Count == 0 ? s_empty : new DeviceExportTable(assembly.Name, records.ToImmutable());
    }

    private static bool TryRead(AttributeData attribute, string assemblyName, out ImportedDeviceRecord imported)
    {
        imported = default;
        var arguments = attribute.ConstructorArguments;
        if (arguments.Length != 4 ||
            arguments[0].Value is not int formatVersion ||
            arguments[1].Value is not string preludeHash ||
            arguments[2].Value is not string kind ||
            arguments[3].Value is not string id)
        {
            return false;
        }

        var named = new Dictionary<string, TypedConstant>(StringComparer.Ordinal);
        foreach (var pair in attribute.NamedArguments)
        {
            named[pair.Key] = pair.Value;
        }

        var names = new DeviceExportRecord.ExportNames(
            CppName: GetString(named, AttributeNames.Names.CppName),
            CppFullName: GetString(named, AttributeNames.Names.CppFullName),
            DefinedNames: GetArray(named, AttributeNames.Names.DefinedNames),
            DefinedIds: GetArray(named, AttributeNames.Names.DefinedIds),
            DefinedFullNames: GetArray(named, AttributeNames.Names.DefinedFullNames));

        var traits = new DeviceExportRecord.FunctionTraits(
            FrameName: GetString(named, AttributeNames.Traits.FrameName),
            FrameDependencies: GetArray(named, AttributeNames.Traits.FrameDependencies),
            Suspends: GetBool(named, AttributeNames.Traits.Suspends),
            ReachesBlockBarrier: GetBool(named, AttributeNames.Traits.ReachesBlockBarrier),
            IsParallelDependent: GetBool(named, AttributeNames.Traits.IsParallelDependent),
            ReachesDynamicSharedMemory: GetBool(named, AttributeNames.Traits.ReachesDynamicSharedMemory),
            DynamicSharedMemorySites: GetArray(named, AttributeNames.Traits.DynamicSharedMemorySites),
            Effect: named.TryGetValue(AttributeNames.Traits.Effect, out var effect) && effect.Value is string e
                ? e
                : DeviceExportRecord.FunctionTraits.None.Effect,
            ManagedStateMachine: GetBool(named, AttributeNames.Traits.ManagedStateMachine),
            ManagedVersion: GetBool(named, AttributeNames.Traits.ManagedVersion),
            DivergentConditionParameters: GetInt(named, AttributeNames.Traits.DivergentConditionParameters),
            DivergentExitOnlyParameters: GetInt(named, AttributeNames.Traits.DivergentExitOnlyParameters),
            HasExitOnlyBarrier: GetBool(named, AttributeNames.Traits.HasExitOnlyBarrier),
            ReachesArrivalBarrier: GetBool(named, AttributeNames.Traits.ReachesArrivalBarrier),
            ReachesSharedMemory: GetBool(named, AttributeNames.Traits.ReachesSharedMemory),
            // [WHY] A record written before the trait existed has none; its ManagedVersion then meant exactly that the
            // function reaches code whose C# meaning only the generated code gives
            ReachesGeneratedMeaning: named.ContainsKey(AttributeNames.Traits.ReachesGeneratedMeaning)
                ? GetBool(named, AttributeNames.Traits.ReachesGeneratedMeaning)
                : GetBool(named, AttributeNames.Traits.ManagedVersion),
            PrivateManagedFrame: GetBool(named, AttributeNames.Traits.PrivateManagedFrame),
            ReachesWarpShuffle: GetBool(named, AttributeNames.Traits.ReachesWarpShuffle),
            ReachesActiveMask: GetBool(named, AttributeNames.Traits.ReachesActiveMask),
            ReachesGridBarrier: GetBool(named, AttributeNames.Traits.ReachesGridBarrier),
            ManagedStackForm: GetBool(named, AttributeNames.Traits.ManagedStackForm),
            StackOnly: GetBool(named, AttributeNames.Traits.StackOnly),
            // [WHY] A record written before the trait existed has none, and its function may throw
            MayThrow: !(named.TryGetValue(AttributeNames.Traits.MayThrow, out var recorded) &&
                        recorded.Value is false));

        var record = new DeviceExportRecord(
            kind,
            id,
            names,
            ReadDialectText(named, AttributeNames.Cuda),
            ReadDialectText(named, AttributeNames.Cpp),
            traits,
            GetString(named, AttributeNames.InternalError),
            GetArray(named, AttributeNames.ErrorSites),
            ReadDialectText(named, AttributeNames.CppStack));

        imported = new ImportedDeviceRecord(record, assemblyName, formatVersion, preludeHash);
        return record.Names.CppName.Length > 0;
    }

    private static DeviceExportRecord.DialectText ReadDialectText(
        Dictionary<string, TypedConstant> named,
        AttributeNames.DialectNames dialect) =>
        new(
            References: GetArray(named, dialect.References),
            Signature: GetString(named, dialect.Signature),
            Body: GetString(named, dialect.Body),
            Dispose: GetString(named, dialect.Dispose),
            Includes: GetArray(named, dialect.Includes),
            Failed: GetBool(named, dialect.Failed));

    private static string GetString(Dictionary<string, TypedConstant> named, string name) =>
        named.TryGetValue(name, out var value) && value.Value is string text ? text : "";

    private static bool GetBool(Dictionary<string, TypedConstant> named, string name) =>
        named.TryGetValue(name, out var value) && value.Value is true;

    private static int GetInt(Dictionary<string, TypedConstant> named, string name) =>
        named.TryGetValue(name, out var value) && value.Value is int number ? number : 0;

    private static EquatableArray<string> GetArray(Dictionary<string, TypedConstant> named, string name)
    {
        if (!named.TryGetValue(name, out var value) || value.Kind != TypedConstantKind.Array || value.Values.IsDefault)
        {
            return default;
        }

        var builder = ImmutableArray.CreateBuilder<string>(value.Values.Length);
        value.Values
            .AsStackEnumerable()
            .Select(static item => item.Value as string ?? "")
            .AddTo(builder);
        return builder.MoveToImmutable().AsEquatableArray();
    }
}
