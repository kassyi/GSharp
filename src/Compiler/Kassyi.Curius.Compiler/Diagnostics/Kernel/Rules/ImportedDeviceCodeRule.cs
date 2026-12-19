using Kassyi.Curius.Compiler.Models;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Reports a use of device code of another assembly that the native module cannot import: a <c>[GpuDeviceFunction]</c>,
/// or a struct's constructor or computed property, whose assembly recorded nothing for it (CURI0088), recorded it for
/// another Curius or failed to transpile it (CURI0089), or gave its C++ name to something else too (CURI0090); and the same for
/// every record that its text reaches through the names it refers to, reported at the use with the dependency's name.
/// </summary>
/// <remarks>
/// [WHY] The consumer's native module copies the text that the declaring assembly recorded, and the records that text
/// refers to (cross-assembly-device-code.md §3.8). Without a usable record the C++ build would fail on an undefined name,
/// a struct constructor would be emitted as an aggregate initialization that skips its body, or a name would bind to
/// another assembly's function; the analyzer stops the build with a Curius diagnostic instead. The generator reports
/// nothing itself and names the call as usual.
/// </remarks>
internal sealed class ImportedDeviceCodeRule : ISyntaxValidationRule<InvocationExpressionSyntax>,
    ISyntaxValidationRule<BaseObjectCreationExpressionSyntax>, ISyntaxValidationRule<MemberAccessExpressionSyntax>,
    ISyntaxValidationRule<ParameterSyntax>, ISyntaxValidationRule<LocalDeclarationStatementSyntax>,
    ISyntaxValidationRule<VariableDeclarationSyntax>, ISyntaxValidationRule<MethodDeclarationSyntax>,
    ISyntaxValidationRule<CollectionExpressionSyntax>
{
    public static readonly ImportedDeviceCodeRule Instance = new();

    private static readonly ConditionalWeakTable<Compilation, ReferenceIndex> s_indices = new();

    private ImportedDeviceCodeRule()
    {
    }

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        CuriusDiagnostics.DeviceFunctionNotExported,
        CuriusDiagnostics.DeviceExportUnusable,
        CuriusDiagnostics.DeviceExportNameCollision);

    public void Analyze(InvocationExpressionSyntax node, ref ValidationContext context) => CheckUses(node, ref context);

    // The Add that C# calls for each element of a collection expression of a struct is a call like a written one, and
    // the user-defined conversion it calls on each item of a spread element a conversion like a written one
    public void Analyze(CollectionExpressionSyntax node, ref ValidationContext context) => CheckUses(node, ref context);

    // A constructor with a body runs it in C#; the struct's record brings the emitted constructor. A target-typed
    // new(...) is a creation as well; both are reported at their new keyword
    public void Analyze(BaseObjectCreationExpressionSyntax node, ref ValidationContext context) =>
        CheckUses(node, ref context);

    // A computed property is a member function of the struct's definition, which the struct's record brings
    public void Analyze(MemberAccessExpressionSyntax node, ref ValidationContext context) =>
        CheckUses(node, ref context);

    // A user-defined conversion operator (implicit or explicit), or the operator true that a condition calls, of an
    // imported struct comes with the struct's record. An implicit operator macro conversion of a ref struct has none:
    // the consumer writes its first-field member itself, as ImportedStructMembers and the exporter leave it out
    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context) => CheckUses(node, ref context);

    /// <summary>
    /// The uses of device code of another assembly at <paramref name="node"/>, each with the declaration its record is
    /// found by, the declaration its message names and where it is reported: the one list of what this rule checks,
    /// which the rule reports and <see cref="FindStackOnlyUses"/> asks. Empty for a node of any other kind than the
    /// ones <see cref="GpuKernelValidationWalker"/> gives to the rule.
    /// </summary>
    internal static ImmutableArray<ImportedUse> FindUses(SyntaxNode node, SemanticModel model)
    {
        UseList uses = default;
        switch (node)
        {
            case InvocationExpressionSyntax invocation when model.GetSymbol(invocation) is IMethodSymbol symbol:
                var location = invocation.Expression switch
                {
                    MemberAccessExpressionSyntax access => access.Name.GetLocation(),
                    _ => invocation.Expression.GetLocation()
                };
                AddCall(symbol, location, model, ref uses);
                break;
            case CollectionExpressionSyntax collection:
                foreach (var call in ImplicitAddCalls.Of(collection, model))
                {
                    if (call.ItemConversion is { } conversion)
                    {
                        AddConversion(conversion, call.Site.GetLocation(), model, ref uses);
                    }

                    AddCall(call.Add, call.Site.GetLocation(), model, ref uses);
                }

                break;
            case BaseObjectCreationExpressionSyntax creation:
                AddCreation(creation, model, ref uses);
                break;
            case MemberAccessExpressionSyntax memberAccess when
                model.GetSymbol(memberAccess) is IPropertySymbol { IsStatic: false } property &&
                property.ContainingType is { } type && StructAbiMembers.HasAccessorFunctions(property) &&
                IsImportedStruct(type, model.Compilation):
                uses.Add(new ImportedUse(type, type, memberAccess.Name.GetLocation()));
                break;
            case MethodDeclarationSyntax method:
                AddOperatorUses(method, model, ref uses);
                break;
            case LocalDeclarationStatementSyntax local when local.UsingKeyword.IsKind(SyntaxKind.UsingKeyword):
                AddDisposed(local.Declaration.Type, local.UsingKeyword.GetLocation(), model, ref uses);
                break;
            case VariableDeclarationSyntax { Parent: UsingStatementSyntax statement } declaration:
                AddDisposed(declaration.Type, statement.UsingKeyword.GetLocation(), model, ref uses);
                break;
        }

        return uses.ToImmutable();
    }

    private static void CheckUses(SyntaxNode node, ref ValidationContext context)
    {
        foreach (var use in FindUses(node, context.SemanticModel))
        {
            Check(use.Symbol, use.Named, use.Location, ref context);
        }
    }

    // An iterator of another assembly is CURI0003 (it is expanded where it is enumerated, from its body)
    private static void AddCall(IMethodSymbol symbol, Location location, SemanticModel model, ref UseList uses)
    {
        var function = (symbol.ReducedFrom ?? symbol).OriginalDefinition;
        if (!function.HasAttribute(KnownAttributes.GpuDeviceFunction) ||
            !DeviceExportTable.IsOutside(function, model.Compilation) ||
            IteratorTypeResolver.IsExternalIteratorCandidate(function))
        {
            return;
        }

        uses.Add(new ImportedUse(function, function, location));
    }

    private static void AddCreation(BaseObjectCreationExpressionSyntax node, SemanticModel model, ref UseList uses)
    {
        if (model.GetSymbol(node) is IMethodSymbol { IsImplicitlyDeclared: false } constructor &&
            constructor.ContainingType is { } type && IsImportedStruct(type, model.Compilation))
        {
            uses.Add(new ImportedUse(constructor, type, node.NewKeyword.GetLocation()));
        }

        // The Add that C# calls for each element of a collection initializer is a call like a written one
        if (node.Initializer is null)
        {
            return;
        }

        foreach (var descendant in node.Initializer.DescendantNodesAndSelf())
        {
            if (descendant is InitializerExpressionSyntax initializer &&
                initializer.IsKind(SyntaxKind.CollectionInitializerExpression) &&
                initializer.FirstAncestorOrSelf<BaseObjectCreationExpressionSyntax>() == node)
            {
                foreach (var call in ImplicitAddCalls.Of(initializer, model))
                {
                    AddCall(call.Add, call.Site.GetLocation(), model, ref uses);
                }
            }
        }
    }

    private static void AddOperatorUses(MethodDeclarationSyntax node, SemanticModel model, ref UseList uses)
    {
        if (model.GetOperation(node) is not { } rootOperation)
        {
            return;
        }

        foreach (var operation in rootOperation.Descendants())
        {
            if (operation is IConversionOperation { Conversion.IsUserDefined: true } conversion &&
                (conversion.Conversion.MethodSymbol ?? conversion.OperatorMethod) is { } method)
            {
                AddConversion(method, conversion.Syntax.GetLocation(), model, ref uses);
            }
            else if (operation is IUnaryOperation
                     {
                         OperatorKind: UnaryOperatorKind.True,
                         IsImplicit: true,
                         OperatorMethod: { ContainingType: { } truthType } truthOperator
                     } unary &&
                     StructTruthOperatorEmitter.IsTruthOperator(truthOperator) &&
                     IsImportedStruct(truthType, model.Compilation))
            {
                // The operator that C# calls to test a struct in a condition (if, while, ?:)
                uses.Add(new ImportedUse(truthOperator, truthOperator, unary.Syntax.GetLocation()));
            }
        }
    }

    // A user-defined conversion declared in a struct of another assembly
    private static void AddConversion(IMethodSymbol method, Location location, SemanticModel model, ref UseList uses)
    {
        if (method is { MethodKind: MethodKind.Conversion, ContainingType: { } type } &&
            !IsFirstFieldMacroConversion(method, type) &&
            IsImportedStruct(type, model.Compilation))
        {
            uses.Add(new ImportedUse(method, method, location));
        }
    }

    // An implicit operator macro conversion of a ref struct: the consumer writes it itself as the member that reads or
    // writes the first field (StructConversionEmitter.WriteRefStructConversionMember), so it needs no record. Any other
    // operator macro conversion has no C++ member there and is checked as any imported conversion
    private static bool IsFirstFieldMacroConversion(IMethodSymbol method, INamedTypeSymbol type) =>
        type.IsRefLikeType &&
        method.Name == WellKnownMemberNames.ImplicitConversionName &&
        method.HasAttribute(KnownAttributes.GpuOperatorMacro);

    // A struct used as a type (a local, a parameter, a type argument, an array element, a field of the consumer's own
    // struct): its record is imported by its name (or, when it cannot be, the struct is defined from metadata), so
    // only a C++ name that two references give to the same path is a problem (CURI0090), reported at the written type
    public void Analyze(ParameterSyntax node, ref ValidationContext context)
    {
        if (node.Type is { } type)
        {
            CheckTypeUse(type, ref context);
        }
    }

    private static void CheckTypeUse(TypeSyntax typeSyntax, ref ValidationContext context)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetTypeInfo(typeSyntax).Type is not { } type)
        {
            return;
        }

        var index = s_indices.GetValue(compilation, static c => new ReferenceIndex(c));
        if (FindTypeCollision(type, compilation, index, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)) is
            ({ } colliding, var imported, { } other))
        {
            context.ReportDiagnostic(CuriusDiagnostics.DeviceExportNameCollision, typeSyntax.GetLocation(),
                FormatName(colliding), imported.AssemblyName, other, imported.Record.Names.CppName);
        }
    }

    // The first struct of another assembly that the type is or holds (type arguments, array elements, the instance
    // fields of the compilation's own structs) whose C++ name two references give
    private static (INamedTypeSymbol? Type, ImportedDeviceRecord Record, string? Other) FindTypeCollision(
        ITypeSymbol type, Compilation compilation, ReferenceIndex index, HashSet<ITypeSymbol> visited)
    {
        if (type is IArrayTypeSymbol array)
        {
            return FindTypeCollision(array.ElementType, compilation, index, visited);
        }

        if (type is not INamedTypeSymbol named ||
            GrowingGenericStructs.IsLargerConstruction(named, visited) ||
            !visited.Add(named))
        {
            return default;
        }

        if (IsImportedStruct(named, compilation) && DeviceExportTable.TryFind(named, out var imported) &&
            index.FindCollision(imported) is { } other)
        {
            return (named, imported, other);
        }

        foreach (var argument in named.TypeArguments)
        {
            if (FindTypeCollision(argument, compilation, index, visited) is ({ }, _, { }) found)
            {
                return found;
            }
        }

        if (named.TypeKind != TypeKind.Struct || DeviceExportTable.IsOutside(named, compilation))
        {
            return default;
        }

        foreach (var member in named.GetMembers())
        {
            if (member is IFieldSymbol { IsStatic: false } field &&
                FindTypeCollision(field.Type, compilation, index, visited) is ({ }, _, { }) found)
            {
                return found;
            }
        }

        return default;
    }

    // using var x = ...: the Dispose of a struct of another assembly comes with its record
    public void Analyze(LocalDeclarationStatementSyntax node, ref ValidationContext context) =>
        CheckUses(node, ref context);

    // using (var x = ...) { }
    public void Analyze(VariableDeclarationSyntax node, ref ValidationContext context)
    {
        CheckUses(node, ref context);
        CheckTypeUse(node.Type, ref context);
    }

    // [WHY] Without a record the transpiler reports the Dispose as CURI0003 (no body in this compilation); with one that
    // cannot be used (another Curius, failed in the dialect) this rule reports it, and the transpiler stays silent
    private static void AddDisposed(TypeSyntax typeSyntax, Location location, SemanticModel model, ref UseList uses)
    {
        if (model.GetTypeInfo(typeSyntax).Type is INamedTypeSymbol type &&
            IsImportedStruct(type, model.Compilation) && DeviceExportTable.TryFind(type, out _))
        {
            uses.Add(new ImportedUse(type, type, location));
        }
    }

    // A struct of another Curius assembly (not of Kassyi.Curius.Core or the BCL, whose types the dialects map)
    private static bool IsImportedStruct(INamedTypeSymbol type, Compilation compilation) =>
        EmittedUserTypes.IsEmittedUserType(type) &&
        !type.ContainingNamespace.IsCoreNamespace() &&
        type.ContainingAssembly is { } assembly &&
        !string.Equals(assembly.Name, TypeConstants.CoreNamespace, StringComparison.Ordinal) &&
        DeviceExportTable.IsOutside(type, compilation);

    // symbol is what the record is found by (a function, a struct, a constructor); named is what the message names
    private static void Check(ISymbol symbol, ISymbol named, Location location, ref ValidationContext context)
    {
        foreach (var problem in FindProblems(symbol, named, context.SemanticModel.Compilation, context.Dialect.IsCuda,
                     context.NeedsManagedStateMachines, context.BothOnStacks))
        {
            ReportProblem(problem, location, ref context);
        }
    }

    /// <summary>
    /// Why <paramref name="symbol"/> of another assembly cannot be used in the dialect: it has no record (CURI0088), its
    /// record cannot be used (CURI0089, CURI0090), or a record that its text reaches cannot. Empty when it can be used.
    /// The analyzer reports them at the use; the transpiler fails at a use that no analyzer rule walks.
    /// </summary>
    /// <param name="symbol">What the record is found by: a function, a struct, a constructor or a conversion.</param>
    /// <param name="named">What the message names.</param>
    /// <param name="compilation">The compilation that uses it.</param>
    /// <param name="isCuda">Whether the dialect is CUDA.</param>
    /// <param name="needsManagedStateMachines">Whether the use runs a managed state machine.</param>
    /// <param name="bothOnStacks">Whether both CPU paths run on the stacks.</param>
    internal static ImmutableArray<Problem> FindProblems(ISymbol symbol, ISymbol named, Compilation compilation,
        bool isCuda, bool needsManagedStateMachines = false, bool bothOnStacks = false)
    {
        var assemblyName = named.ContainingAssembly?.Name ?? "";
        var displayName = FormatName(named);
        if (!DeviceExportTable.TryFind(symbol, out var imported))
        {
            return [new Problem(CuriusDiagnostics.DeviceFunctionNotExported, [displayName, assemblyName])];
        }

        var index = s_indices.GetValue(compilation, static c => new ReferenceIndex(c));
        var problem = index.CheckRecord(imported, displayName, isCuda, others: null, needsManagedStateMachines,
            bothOnStacks);
        // The records that the text reaches, each checked as the record of the use
        return problem.Descriptor == null ? index.CheckDependencies(imported, isCuda, bothOnStacks) : [problem];
    }

    private static void ReportProblem(Problem problem, Location location, ref ValidationContext context)
    {
        if (problem.Descriptor != null)
        {
            context.ReportDiagnostic(problem.Descriptor, location, problem.Arguments);
        }
    }

    /// <summary>
    /// Whether a use of <paramref name="imported"/> is a use of a function that has only a stack form, by a caller that
    /// runs a managed state machine (<paramref name="needsManagedStateMachine"/>): the use that CURI0089 reports unless
    /// both CPU paths run on stacks. A record that is not compatible or failed in the dialect is another CURI0089 and
    /// not this form (<see cref="ReferenceIndex.CheckRecord"/> returns that problem first).
    /// </summary>
    internal static bool IsStackOnlyUse(ImportedDeviceRecord imported, bool isCuda, bool needsManagedStateMachine) =>
        needsManagedStateMachine && imported.IsCompatible && !imported.FailedFor(isCuda) &&
        imported.Record is { Kind: DeviceExportRecord.FunctionKind, Traits.StackOnly: true };

    /// <summary>
    /// The uses in <paramref name="method"/> of a function of another assembly that has only a stack form
    /// (<see cref="IsStackOnlyUse"/>), at the places this rule reports them: the walk of
    /// <see cref="GpuKernelValidationWalker"/> over the same nodes, asking <see cref="FindUses"/> at each.
    /// </summary>
    /// <param name="method">The kernel or device function.</param>
    /// <param name="model">The semantic model of its tree.</param>
    /// <param name="isCuda">Whether the dialect is CUDA.</param>
    /// <param name="needsManagedStateMachines">
    /// Whether the method runs a managed state machine (<see cref="ValidationContext.NeedsManagedStateMachines"/>).
    /// </param>
    internal static ImmutableArray<StackOnlyUse> FindStackOnlyUses(SyntaxNode method, SemanticModel model, bool isCuda,
        bool needsManagedStateMachines)
    {
        if (!needsManagedStateMachines)
        {
            return ImmutableArray<StackOnlyUse>.Empty;
        }

        var found = ImmutableArray.CreateBuilder<StackOnlyUse>();
        foreach (var node in method.DescendantNodesAndSelf())
        {
            foreach (var use in FindUses(node, model))
            {
                if (DeviceExportTable.TryFind(use.Symbol, out var imported) &&
                    IsStackOnlyUse(imported, isCuda, needsManagedStateMachines))
                {
                    found.Add(new StackOnlyUse(use.Location, FormatName(use.Named), imported.AssemblyName));
                }
            }
        }

        return found.ToImmutable();
    }

    internal static string FormatName(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor } constructor => constructor.ContainingType.Name,
        IMethodSymbol method when method.ContainingType != null => ExtensionBlocks.GetHostTypeName(method) + "." + method.Name,
        _ => symbol.Name
    };

    /// <summary>A diagnostic to report at the use, with its message arguments; none when the descriptor is null.</summary>
    internal readonly record struct Problem(DiagnosticDescriptor? Descriptor, object[] Arguments);

    /// <summary>
    /// A use of device code of another assembly: <see cref="Symbol"/> is what its record is found by (a function, a
    /// struct, a constructor or a conversion), <see cref="Named"/> what the message names, <see cref="Location"/> where
    /// it is reported.
    /// </summary>
    internal readonly record struct ImportedUse(ISymbol Symbol, ISymbol Named, Location Location);

    /// <summary>
    /// A use of a function that has only a stack form: the name the message gives it, the assembly that declares it and
    /// where it is reported.
    /// </summary>
    internal readonly record struct StackOnlyUse(Location Location, string FunctionName, string AssemblyName);

    // The uses of one node; most nodes have none, so the builder is made on the first
    private struct UseList
    {
        private ImmutableArray<ImportedUse>.Builder? _uses;

        public void Add(ImportedUse use) => (_uses ??= ImmutableArray.CreateBuilder<ImportedUse>()).Add(use);

        public readonly ImmutableArray<ImportedUse> ToImmutable() => _uses?.ToImmutable() ?? [];
    }

    /// <summary>
    /// The records of every assembly that a compilation references, by the C++ names they define, and the problems of
    /// the records that each record's text reaches (per record and dialect, computed once).
    /// </summary>
    private sealed class ReferenceIndex
    {
        private readonly Compilation _compilation;
        private readonly Dictionary<string, ImportedDeviceRecord[]> _byName;
        private readonly ConcurrentDictionary<(string Assembly, string Id, bool IsCuda, bool BothOnStacks), ImmutableArray<Problem>> _dependencies = new();

        public ReferenceIndex(Compilation compilation)
        {
            _compilation = compilation;
            var byName = new Dictionary<string, ImmutableArray<ImportedDeviceRecord>.Builder>(StringComparer.Ordinal);
            foreach (var reference in compilation.References)
            {
                if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
                {
                    continue;
                }

                foreach (var imported in DeviceExportTable.ForAssembly(assembly).Records)
                {
                    Add(byName, imported.Record.Names.CppName, imported);
                    foreach (var name in imported.Record.Names.DefinedNames)
                    {
                        Add(byName, name, imported);
                    }
                }
            }

            _byName = new Dictionary<string, ImportedDeviceRecord[]>(byName.Count, StringComparer.Ordinal);
            foreach (var pair in byName)
            {
                _byName[pair.Key] = pair.Value.ToArray();
            }
        }

        /// <summary>
        /// Why <paramref name="imported"/> cannot be used in the dialect: another Curius, a failed text, or a C++ name that
        /// another assembly (<paramref name="others"/>, all the records of the name) or the compilation also gives.
        /// </summary>
        public Problem CheckRecord(ImportedDeviceRecord imported, string displayName, bool isCuda,
            ImportedDeviceRecord[]? others, bool needsManagedStateMachine = false, bool bothOnStacks = false)
        {
            var assemblyName = imported.AssemblyName;
            if (!imported.IsCompatible)
            {
                return new Problem(CuriusDiagnostics.DeviceExportUnusable,
                [
                    displayName, assemblyName,
                    $"it was written by another version of Curius (record format {imported.FormatVersion}, prelude " +
                    $"{imported.PreludeHash}; this Curius: {DeviceExportRecord.CurrentFormatVersion}, " +
                    $"{DeviceExportRecord.CurrentPreludeHash})"
                ]);
            }

            if (imported.FailedFor(isCuda))
            {
                var dialect = isCuda ? "CUDA" : "C++";
                return new Problem(CuriusDiagnostics.DeviceExportUnusable,
                [
                    displayName, assemblyName,
                    imported.Record.InternalError.Length > 0
                        ? $"the build of '{assemblyName}' could not transpile it for the {dialect} dialect; the generator failed with {imported.Record.InternalError}"
                        : $"the build of '{assemblyName}' could not transpile it for the {dialect} dialect; see the diagnostics of that build"
                ]);
            }

            // A stack-only function has no state machine: only a caller that would run one needs both CPU paths on the
            // stacks (a CUDA kernel calls the CUDA text, which has no state machine either)
            if (IsStackOnlyUse(imported, isCuda, needsManagedStateMachine))
            {
                if (!bothOnStacks)
                {
                    return new Problem(CuriusDiagnostics.DeviceExportUnusable,
                    [
                        displayName, assemblyName,
                        $"'{displayName}' of '{assemblyName}' runs only on the stack models; build the consumer with " +
                        "CuriusNativeBarrierModel=Stack and CuriusManagedBarrierModel=Stack"
                    ]);
                }
            }
            // The managed form of the caller calls the function's managed state machine in its assembly; the state
            // machines of what that one reaches come with it (its assembly emits it only with them)
            else if (needsManagedStateMachine &&
                     imported.Record is
                     {
                         Kind: DeviceExportRecord.FunctionKind,
                         Traits: { Suspends: true, ManagedStateMachine: false }
                     })
            {
                return new Problem(CuriusDiagnostics.DeviceExportUnusable,
                [
                    displayName, assemblyName,
                    $"it waits at a barrier, and the build of '{assemblyName}' did not emit its managed state machine, which the managed form of this call runs (the fallback of the C++ dialect, or the state machine of an exported device function)"
                ]);
            }

            if (FindCollision(imported, others ?? Find(imported.Record.Names.CppName)) is { } other)
            {
                return new Problem(CuriusDiagnostics.DeviceExportNameCollision,
                    [displayName, assemblyName, other, imported.Record.Names.CppName]);
            }

            return default;
        }

        /// <summary>The problems of the records that the text of <paramref name="imported"/> reaches.</summary>
        public ImmutableArray<Problem> CheckDependencies(ImportedDeviceRecord imported, bool isCuda,
            bool bothOnStacks) =>
            _dependencies.GetOrAdd((imported.AssemblyName, imported.Record.Id, isCuda, bothOnStacks),
                key => Walk(imported, key.IsCuda, key.BothOnStacks));

        private ImmutableArray<Problem> Walk(ImportedDeviceRecord start, bool isCuda, bool bothOnStacks)
        {
            var problems = ImmutableArray.CreateBuilder<Problem>();
            var visited = new HashSet<(string, string)>
            {
                (start.AssemblyName, start.Record.Id)
            };
            var pending = new Queue<(string Name, ImportedDeviceRecord Referrer)>();
            foreach (var name in start.Record.GetDialect(isCuda).References)
            {
                pending.Enqueue((name, start));
            }

            var reported = new HashSet<string>(StringComparer.Ordinal);
            while (pending.Count > 0)
            {
                var (name, referrer) = pending.Dequeue();
                var candidates = Find(name);
                if (candidates.Length == 0)
                {
                    if (reported.Add(name))
                    {
                        var (display, assembly) = DescribeUnresolved(name, referrer.AssemblyName);
                        problems.Add(new Problem(CuriusDiagnostics.DeviceFunctionNotExported, [display, assembly]));
                    }

                    continue;
                }

                var chosen = Choose(candidates, referrer.AssemblyName);
                if (!visited.Add((chosen.AssemblyName, chosen.Record.Id)))
                {
                    continue;
                }

                var problem = CheckRecord(chosen, DescribeRecord(chosen.Record), isCuda, candidates,
                    bothOnStacks: bothOnStacks);
                if (problem.Descriptor != null)
                {
                    problems.Add(problem);
                    continue;
                }

                foreach (var reference in chosen.Record.GetDialect(isCuda).References)
                {
                    pending.Enqueue((reference, chosen));
                }
            }

            return problems.ToImmutable();
        }

        private ImportedDeviceRecord[] Find(string name) => _byName.TryGetValue(name, out var records) ? records : [];

        // The record of the referring assembly first, as the import does (DeviceImportAssembler.Resolve)
        private static ImportedDeviceRecord Choose(ImportedDeviceRecord[] candidates, string assembly)
        {
            foreach (var candidate in candidates)
            {
                if (string.Equals(candidate.AssemblyName, assembly, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        /// <summary>The assembly (or this compilation) that gives the record's C++ name to another declaration.</summary>
        public string? FindCollision(ImportedDeviceRecord imported) =>
            FindCollision(imported, Find(imported.Record.Names.CppName));

        // The assembly (or this compilation) that gives the record's C++ name to another declaration, or null
        private string? FindCollision(ImportedDeviceRecord imported, ImportedDeviceRecord[] records)
        {
            foreach (var other in records)
            {
                if (!string.Equals(other.AssemblyName, imported.AssemblyName, StringComparison.Ordinal))
                {
                    return other.AssemblyName;
                }
            }

            // The compilation declares the same path: its own device code takes the same name
            return DeviceExportTable.IsDeclaredIn(imported.Record, _compilation) ? _compilation.AssemblyName ?? "" : null;
        }

        // The C# name of a record, from its symbol when the compilation sees it, else from its ID (an internal function
        // of a metadata reference is not imported)
        private string DescribeRecord(DeviceExportRecord record)
        {
            if (DocumentationCommentId.GetFirstSymbolForDeclarationId(DeviceExportTable.ToDefinitionId(record.Id),
                    _compilation) is { } symbol)
            {
                return FormatName(symbol);
            }

            var id = record.Id.Length > 2 && record.Id[1] == ':' ? record.Id[2..] : record.Id;
            var end = id.IndexOfAny(['(', '{', '`']);
            var path = end >= 0 ? id[..end] : id;
            return LastSegments(path, record.Kind == DeviceExportRecord.FunctionKind ? 2 : 1);
        }

        // The C# name of a C++ name that no record defines, and the assembly that declares its type when the compilation
        // sees it (else the assembly whose record refers to it)
        private (string Display, string Assembly) DescribeUnresolved(string name, string referrer)
        {
            if (!CuriusNameEncoding.TryDecode(name, out var path) || path.Length == 0)
            {
                return (name, referrer);
            }

            // The longest prefix of the path that names a type: the function's type, or the type itself
            var display = LastSegments(path, name.StartsWith(CuriusNameEncoding.FunctionPrefix, StringComparison.Ordinal) ? 2 : 1);
            for (var end = path.Length; end > 0; end = path.LastIndexOf('.', end - 1))
            {
                if (_compilation.GetTypeByMetadataName(path[..end]) is { ContainingAssembly: { } assembly })
                {
                    return (display, assembly.Name);
                }
            }

            return (display, referrer);
        }

        private static string LastSegments(string path, int count)
        {
            var start = path.Length;
            for (var i = 0; i < count && start > 0; i++)
            {
                start = path.LastIndexOf('.', start - 1);
                if (start < 0)
                {
                    return path;
                }
            }

            return path[(start + 1)..];
        }

        private static void Add(Dictionary<string, ImmutableArray<ImportedDeviceRecord>.Builder> byName, string name,
            ImportedDeviceRecord imported)
        {
            if (!byName.TryGetValue(name, out var list))
            {
                list = ImmutableArray.CreateBuilder<ImportedDeviceRecord>();
                byName[name] = list;
            }

            list.Add(imported);
        }
    }
}
