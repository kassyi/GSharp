using Kassyi.Curius.Compiler.Aot;
using Kassyi.Curius.Compiler.Instantiation;
using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Targets;
using Kassyi.Curius.Compiler.Transpiler.Managed;

namespace Kassyi.Curius.Compiler;

/// <summary>Roslyn incremental source generator that transpiles C# GPU kernels to CUDA C++ and emits host invocations.</summary>
[Generator]
public class GpuKernelGenerator : IIncrementalGenerator
{
    /// <summary>The tracking name of the step that transpiles each <c>[GpuKernel]</c>, for incremental-caching tests.</summary>
    public const string KernelTrackingName = "GpuKernelMethod";

    /// <summary>The tracking name of the step that transpiles each <c>[GpuDeviceFunction]</c>.</summary>
    public const string DeviceFunctionTrackingName = "GpuDeviceFunction";

    /// <summary>The tracking name of the step that builds the model of each kernel class, which its wrapper is emitted from.</summary>
    public const string KernelClassTrackingName = "GpuKernelClass";

    /// <summary>The tracking name of the input of the output that emits the shared prelude and device function sources.</summary>
    public const string SharedSourcesTrackingName = "GpuSharedSourcesInput";

    /// <summary>The tracking name of the input of the output that emits each kernel class's wrapper.</summary>
    public const string KernelWrapperTrackingName = "GpuKernelWrapperInput";

    /// <summary>The tracking name of the input of the output that emits each class's managed device state machines.</summary>
    public const string DeviceStateMachinesTrackingName = "GpuDeviceStateMachinesInput";

    /// <summary>
    /// The tracking name of the step that finds the structs with a member to copy for the managed path (#1073). It reads
    /// the syntax only; the holder classes are rendered from the compilation on every edit
    /// (<see cref="ManagedMemberHoldersTrackingName"/>).
    /// </summary>
    public const string ManagedMemberSitesTrackingName = "GpuManagedMemberSites";

    /// <summary>The tracking name of the input of the output that emits the holder classes of the struct members (#1073).</summary>
    public const string ManagedMemberHoldersTrackingName = "GpuManagedMemberHoldersInput";

    /// <summary>The tracking name of the input of the output that writes the AOT artifact.</summary>
    public const string AotArtifactTrackingName = "GpuAotArtifactInput";

    /// <summary>The tracking name of the input of the output that emits the CUDA module context.</summary>
    public const string ModuleContextTrackingName = "GpuModuleContextInput";

    /// <summary>The tracking name of the step that renders each struct that the assembly exports on its own.</summary>
    public const string StructExportTrackingName = "GpuStructExport";

    /// <summary>The tracking name of the input of the output that writes the device code export records.</summary>
    public const string DeviceExportsTrackingName = "GpuDeviceExportsInput";

    /// <summary>The tracking name of the step that collects site keys of type-keyed shared memory creations (#543).</summary>
    public const string TypeKeyedSitesTrackingName = "GpuTypeKeyedSites";

    /// <summary>The tracking name of the input of the output that registers type-keyed shared memory sites (#543).</summary>
    public const string TypeKeyedSitesRegistrationTrackingName = "GpuTypeKeyedSitesRegistrationInput";

    /// <summary>
    /// The tracking name of the input of the output that reports the ref locals the CPU state machines would keep in
    /// their frames (#1640). It reads the compilation to place each diagnostic in the user's tree, so it runs again on
    /// every edit; it only reports.
    /// </summary>
    public const string HeldRefLocalsTrackingName = "GpuHeldRefLocalsInput";

    /// <summary>
    /// The tracking name of the input of the output that reports the target architectures without launch limits in
    /// the table of the compiler (CURI0114). It reads only the build options and whether there are kernels.
    /// </summary>
    public const string TargetArchitecturesTrackingName = "GpuTargetArchitecturesInput";

    /// <summary>
    /// The tracking name of the step that reads the device code export records of the referenced assemblies, which the
    /// native module imports from.
    /// </summary>
    public const string DeviceImportTableTrackingName = "GpuDeviceImports";

    private static bool CheckSuppressCuri5001(MethodDeclarationSyntax methodDeclaration)
    {
        var root = methodDeclaration.SyntaxTree.GetRoot();
        if (!root.ContainsDirectives)
        {
            return false;
        }

        var suppressCuri5001 = false;
        var nodes = root.DescendantNodes(TextSpan.FromBounds(0, methodDeclaration.Span.End), descendIntoTrivia: true);

        foreach (var node in nodes)
        {
            if (node is not PragmaWarningDirectiveTriviaSyntax pragma)
            {
                continue;
            }

            foreach (var errorCode in pragma.ErrorCodes)
            {
                if (errorCode is not IdentifierNameSyntax id || id.Identifier.ValueText != "CURI5001")
                {
                    continue;
                }

                if (pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
                {
                    suppressCuri5001 = true;
                }
                else if (pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.RestoreKeyword))
                {
                    suppressCuri5001 = false;
                }
            }
        }

        return suppressCuri5001;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var configProvider = context.AnalyzerConfigOptionsProvider
            .Select((options, _) =>
            {
                var dialect = TranspilerDialects.GetName(options.GlobalOptions);

                options.GlobalOptions.TryGetValue("build_property.CuriusEmitSource", out var emitSrcStr);
                var emitSource = string.Equals(emitSrcStr, "true", StringComparison.OrdinalIgnoreCase);

                options.GlobalOptions.TryGetValue("build_property.IntermediateOutputPath", out var objPath);
                options.GlobalOptions.TryGetValue("build_property.MSBuildProjectDirectory", out var projDir);
                if (string.IsNullOrWhiteSpace(projDir))
                {
                    options.GlobalOptions.TryGetValue("build_property.ProjectDir", out projDir);
                }

                var intermediatePath = !string.IsNullOrWhiteSpace(objPath) && !string.IsNullOrWhiteSpace(projDir)
                    ? Path.Combine(projDir, objPath)
                    : null;

                // Exported unless the project turns it off
                options.GlobalOptions.TryGetValue("build_property.CuriusExportDeviceCode", out var exportStr);
                var exportDeviceCode = !string.Equals(exportStr, "false", StringComparison.OrdinalIgnoreCase);

                options.GlobalOptions.TryGetValue("build_property.CuriusCheckedBuild", out var checkedStr);
                var isCheckedBuild = string.Equals(checkedStr, "true", StringComparison.OrdinalIgnoreCase);

                // The launch limits of the GPUs the fatbin may run on, from the same setting nvcc compiles for
                options.GlobalOptions.TryGetValue("build_property.CuriusTargetArchitectures", out var architectures);
                var targetLimits = GpuArchitectureLimits.Resolve(architectures);
                var managedBarrierModel = ManagedBarrierModels.Read(options.GlobalOptions);
                options.GlobalOptions.TryGetValue("build_property.CuriusNativeStackBytes", out var stackBytesStr);
                uint? nativeStackBytes = ParseNativeStackBytes(stackBytesStr);

                return new GeneratorConfig(dialect, emitSource, intermediatePath, exportDeviceCode, isCheckedBuild,
                    targetLimits)
                {
                    ManagedBarrierModel = managedBarrierModel,
                    NativeBarrierModel = NativeBarrierModels.Read(options.GlobalOptions),
                    NativeStackBytes = nativeStackBytes
                };
            });

        // The wrappers take only the module name from the compilation, so this value compares equal across edits and
        // the steps after it stay cached; the compilation itself is never combined with an output
        var hostOptions = context.CompilationProvider
            .Select(static (compilation, _) => AotModuleNames.GetModuleName(compilation))
            .Combine(configProvider)
            .Select(static (input, _) => new HostEmitOptions(input.Right, input.Left));

        var aotTarget = context.CompilationProvider.Select(static (compilation, _) => AotTarget.Create(compilation));

        // The records of the referenced assemblies, read from metadata; equal across edits that keep the references.
        // [WHY] CuriusDeviceImportExclude exists for the generator snapshot tests only, not for projects: a snapshot
        // compiles one kernel file of Kassyi.Curius.Stdlib.GpuMath against that assembly itself, whose records of the
        // file's own functions must not be imported (a real build compiles the file with the rest of its assembly)
        var importExclusions = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) =>
                options.GlobalOptions.TryGetValue("build_property.CuriusDeviceImportExclude", out var excluded)
                    ? excluded ?? ""
                    : "");
        var deviceImports = context.CompilationProvider
            .Combine(importExclusions)
            .Select(static (input, _) => DeviceImportAssembler.Collect(input.Left, input.Right))
            .WithTrackingName(DeviceImportTableTrackingName);

        var runsOnNativeStacks = NativeStackPipeline.Switch(configProvider);
        var exportsDeviceCode = configProvider.Select(static (value, _) => value.ExportDeviceCode);

        // ForAttributeWithMetadataName resolves the attribute through the symbol, so an alias of it is found as well; the
        // predicate only checks the node kind
        var kernelMethods = NativeStackPipeline.Translate(
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    KnownAttributes.GpuKernelMetadataName,
                    predicate: static (node, _) => node is MethodDeclarationSyntax,
                    transform: NativeStackPipeline.Capture),
                runsOnNativeStacks,
                TranspileKernel)
            .WithTrackingName(KernelTrackingName)
            .Where(static m => m.HasValue)
            .Select(static (m, _) => m.GetValueOrDefault());

        var deviceMethods = NativeStackPipeline.Translate(
                context.SyntaxProvider.ForAttributeWithMetadataName(
                    KnownAttributes.GpuDeviceFunctionMetadataName,
                    predicate: static (node, _) => node is MethodDeclarationSyntax,
                    transform: NativeStackPipeline.Capture),
                runsOnNativeStacks,
                exportsDeviceCode,
                static (ctx, _) => TranspileDeviceMethod(ctx))
            .WithTrackingName(DeviceFunctionTrackingName)
            .Where(static m => m.HasValue)
            .Select(static (m, _) => m.GetValueOrDefault());

        var allKernels = kernelMethods.Collect();
        var allDevices = deviceMethods.Collect();
        var stackForms = ManagedStackPipeline.Forms(context.CompilationProvider, configProvider);
        var kernelsWithStackForms = ManagedStackPipeline.AttachToKernels(allKernels, stackForms);

        // [WHY] A ref local that the CPU state machine would keep in its frame and CURI0039 does not report is the
        // generator's own finding, from the lowering (#1640); reported for the CPU dialect only, which lowers (#929).
        // CURI0121 rides along, also on a CUDA build that exports device code (ReportHeldRefLocals). When both CPU
        // paths run on stacks, the safety net also reports lifted cross-barrier locals for any fallback kernel.
        var stackSafetyNetInput = kernelsWithStackForms
            .Combine(stackForms.Select(static (forms, _) => forms.Fallbacks))
            .Combine(configProvider)
            .Select(static (input, _) =>
                input.Right.Models is { BothOnStacks: true, BuildsCpuPaths: true }
                    ? (KernelStatuses: HeldRefLocalReports.CreateKernelStackStatuses(input.Left.Left),
                        ManagedFallbacks: input.Left.Right)
                    : default);
        var heldRefLocalSites = kernelMethods
            .Select(static (kernel, _) => kernel.HeldRefLocalSites)
            .Collect()
            .Combine(deviceMethods.Select(static (device, _) => device.HeldRefLocalSites).Collect())
            .Combine(configProvider)
            .Combine(context.CompilationProvider)
            .Combine(stackSafetyNetInput)
            .WithTrackingName(HeldRefLocalsTrackingName);
        context.RegisterSourceOutput(heldRefLocalSites,
            static (spc, input) => HeldRefLocalReports.ReportHeldRefLocals(
                spc,
                input.Left.Left.Left.Left,
                input.Left.Left.Left.Right,
                input.Left.Left.Right,
                input.Left.Right,
                input.Right.KernelStatuses,
                input.Right.ManagedFallbacks));

        // The structs that other assemblies can name and whose device definition a consumer cannot build from metadata;
        // the structs that device code uses come with the functions
        var standaloneStructs = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax
                {
                    ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword
                },
                transform: static (ctx, _) => RenderStandaloneStruct(ctx))
            .WithTrackingName(StructExportTrackingName)
            .Where(static records => !records.IsDefaultOrEmpty)
            .Collect();

        // A project without kernels gets nothing, not even the sources of its device functions
        var hasKernels = allKernels.Select(static (kernels, _) => !kernels.IsDefaultOrEmpty);

        // The class models come from the kernels of one compilation (#383); each class and the warmup list compare on
        // their own, so an edit reruns only the outputs whose model changed
        // The imported text is resolved once for all outputs; an edit that reaches the same records leaves it equal
        var importedCode = allKernels.Combine(allDevices).Combine(deviceImports).Combine(configProvider)
            .Select(static (input, _) => ResolveImports(input.Left.Right, input.Left.Left.Left,
                GetDistinctDeviceMethods(input.Left.Left.Right), input.Right.IsCuda, input.Right.RunsOnNativeStacks));
        var kernelModule = kernelsWithStackForms.Combine(configProvider.Select(static (config, _) => config.EmitSource))
            .Combine(allDevices).Combine(importedCode)
            .Select(static (input, _) => KernelModuleModel.Create(input.Left.Left.Left, input.Left.Left.Right,
                CollectThrowSites(input.Left.Right, input.Right)));
        var kernelClasses = kernelModule
            .SelectMany(static (module, _) => module.Classes.AsImmutableArray())
            .WithTrackingName(KernelClassTrackingName);
        var warmups = kernelModule.Select(static (module, _) => module.Warmups);
        // [WHY] A library that exports its device code emits its state machines without kernels (C3), and it need not
        // reference StackLinq; equal across edits that keep the references
        var referencesStackLinq = context.CompilationProvider
            .Select(static (compilation, _) => ReferencesAssembly(compilation, WrapperEmitter.StackLinqAssemblyName));
        var stateMachines = allDevices.Combine(stackForms)
            .SelectMany(static (input, _) =>
                DeviceStateMachineGroups.Create(GetDistinctDeviceMethods(input.Left), input.Right.Devices));
        StateMachineFallbackPipeline.Register(context, allKernels, allDevices, stackForms, configProvider);

        // A member of a user struct that the managed path runs as a copy (a Dispose that holds an operator macro, #1073) is
        // copied into a static class beside the struct. The copies depend on the device functions and members they call
        // in other files, so they are rendered from the compilation, on each edit; the output compares by text
        var managedMemberHolders = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => ManagedMemberHolders.IsCandidate(node),
                transform: static (ctx, _) => new ManagedMemberSite(ctx.Node.SyntaxTree, ctx.Node.Span))
            .WithTrackingName(ManagedMemberSitesTrackingName)
            .Collect()
            .Combine(context.CompilationProvider)
            .Select(static (input, _) => ManagedMemberHolders.Render(input.Left, input.Right,
                ReferencesAssembly(input.Right, WrapperEmitter.StackLinqAssemblyName)));
        context.RegisterSourceOutput(
            managedMemberHolders.Combine(configProvider).Combine(hasKernels).WithTrackingName(ManagedMemberHoldersTrackingName),
            static (spc, input) => EmitManagedMemberHolders(spc, input.Left.Left, input.Left.Right, input.Right));

        // The on-demand prelude headers that the kernel sources need (a string, for one); equal across edits that keep them
        var kernelMarks = allKernels.Combine(configProvider)
            .Select(static (input, _) => NativeModuleAssembler.FindOnDemandMarks(input.Left, input.Right.IsCuda));
        context.RegisterSourceOutput(
            allDevices.Combine(importedCode).Combine(configProvider).Combine(hasKernels).Combine(kernelMarks)
                .WithTrackingName(SharedSourcesTrackingName),
            static (spc, input) => EmitSharedSources(spc, input.Left.Left.Left.Left, input.Left.Left.Left.Right,
                input.Left.Left.Right, input.Left.Right, input.Right));
        context.RegisterSourceOutput(kernelClasses.Combine(hostOptions).WithTrackingName(KernelWrapperTrackingName),
            static (spc, input) => EmitKernelClass(spc, input.Left, input.Right));
        context.RegisterSourceOutput(
            stateMachines.Combine(configProvider).Combine(hasKernels.Combine(referencesStackLinq))
                .WithTrackingName(DeviceStateMachinesTrackingName),
            static (spc, input) => EmitDeviceStateMachines(spc, input.Left.Left, input.Left.Right, input.Right.Left,
                input.Right.Right));
        context.RegisterSourceOutput(
            aotTarget.Combine(allKernels).Combine(allDevices).Combine(importedCode).Combine(configProvider)
                .WithTrackingName(AotArtifactTrackingName),
            static (spc, input) => AotModuleWriter.Write(spc, input.Left.Left.Left.Left, input.Left.Left.Left.Right,
                input.Left.Left.Right, input.Left.Right, input.Right));
        context.RegisterSourceOutput(
            configProvider.Combine(hasKernels).WithTrackingName(TargetArchitecturesTrackingName),
            static (spc, input) => ReportUnknownArchitectures(spc, input.Left.TargetLimits, input.Right));
        context.RegisterSourceOutput(
            warmups.Combine(hostOptions).Combine(hasKernels).WithTrackingName(ModuleContextTrackingName),
            static (spc, input) => EmitModuleContext(spc, input.Left.Left, input.Left.Right, input.Right));
        // A library without kernels exports its device functions as well. The records are gathered first, so an edit
        // that changes no record (a kernel body) leaves the output cached
        var deviceExports = allDevices.Combine(allKernels).Combine(standaloneStructs)
            .Combine(stackForms.Select(static (forms, _) => forms.Devices))
            .Combine(configProvider.Select(static (config, _) => config.ExportDeviceCode))
            .Select(static (input, _) => CollectDeviceExports(
                input.Left.Left.Left.Left,
                input.Left.Left.Left.Right,
                input.Left.Left.Right,
                input.Left.Right,
                input.Right));
        context.RegisterSourceOutput(
            deviceExports.Combine(configProvider).WithTrackingName(DeviceExportsTrackingName),
            static (spc, input) => EmitDeviceExports(spc, input.Left, input.Right));

        var typeKeyedSites = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => TypeKeyedSharedMemoryCollector.IsCandidate(node),
                transform: static (ctx, _) => TypeKeyedSharedMemoryCollector.Collect(ctx))
            .WithTrackingName(TypeKeyedSitesTrackingName)
            .Where(static sites => !sites.IsDefaultOrEmpty)
            .Collect();

        var allTypeKeyedSites = typeKeyedSites.Select(static (arrays, _) =>
        {
            if (arrays.IsDefaultOrEmpty)
            {
                return default;
            }

            var set = new HashSet<ulong>();
            foreach (var array in arrays)
            {
                foreach (var site in array)
                {
                    set.Add(site);
                }
            }

            if (set.Count == 0)
            {
                return default;
            }

            var builder = ImmutableArray.CreateBuilder<ulong>(set.Count);
            foreach (var site in set)
            {
                builder.Add(site);
            }
            builder.Sort();
            return builder.MoveToImmutable().AsEquatableArray();
        });

        context.RegisterSourceOutput(
            allTypeKeyedSites.WithTrackingName(TypeKeyedSitesRegistrationTrackingName),
            static (spc, sites) => EmitTypeKeyedSitesRegistration(spc, sites));
    }

    // CURI0114 once per project with kernels, without a location: the setting is an MSBuild property
    private static void ReportUnknownArchitectures(
        SourceProductionContext context,
        TargetLimits limits,
        bool hasKernels)
    {
        if (hasKernels && !limits.UnknownArchitectures.IsDefaultOrEmpty)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                CuriusDiagnostics.TargetArchitectureLimitsUnknown,
                Location.None,
                string.Join(", ", limits.UnknownArchitectures)
            ));
        }
    }

    private static TranspiledKernelResult? TranspileKernel(NativeStackContext context,
        CancellationToken cancellationToken)
    {
        // A kernel that KernelDeclarationAnalyzer rejects (CURI0111, CURI0112) or whose return type cannot be the element
        // of the result array (CURI0004) gets nothing: a launcher in a struct, an interface or a generic method would be
        // a declaration error, which stops the C# build before any analyzer diagnostic of the project is reported
        if (context.TargetNode is not MethodDeclarationSyntax methodDeclaration ||
            context.TargetSymbol is not IMethodSymbol methodSymbol ||
            !KernelDeclaration.IsLaunchable(methodSymbol, context.SemanticModel.Compilation, cancellationToken))
        {
            return null;
        }

        // The values that the host wrappers need are read here, from this compilation, so that a result taken from the
        // cache never refers to an earlier one (#383)
        var header = HostClassHeader.CreateForKernels(methodSymbol.ContainingType, context.SemanticModel.Compilation);
        var host = KernelHostModel.Create(methodSymbol, StructMarshalingEmitter.RenderStructs(methodSymbol),
            context.SemanticModel);

        // An async kernel has no copy in any dialect (AsyncDefinitions); the analyzer reports CURI0046 at the same places
        if (AsyncDefinitions.IsLeftOut(methodSymbol, context.SemanticModel.Compilation))
        {
            var errorSource = NativeModuleAssembler.FormatTranspileFailures(
                DeviceMethodResults.CreateAsyncFailures(methodSymbol)
                    .AsStackEnumerable()
                    .Select(static failure => failure.Format())
                    .ToArray());
            return new TranspiledKernelResult(header, host, errorSource, errorSource, "", default, default, "");
        }

        try
        {
            var cudaFailures = new FailureCollector();
            var cppFailures = new FailureCollector();
            var cudaDialect = new CuriusCudaDialect();
            var cppDialect = new StandardCppDialect();

            var (bodyDeclaration, bodyModel) = GetBodyDeclaration(
                methodDeclaration,
                methodSymbol,
                context.SemanticModel
            );
            var plan = MethodEmissionPlan.Create(bodyDeclaration, bodyModel, isKernel: true);

            var cudaStructs = new StructSourceCollector();
            var cppStructs = new StructSourceCollector();
            var errorSites = new ErrorSiteTable();
            var cudaSource = cudaFailures.Apply(MethodTranspiler.GenerateCudaSource(in plan, cudaFailures.Fail, cudaDialect,
                out var requiredIncludesCuda, cudaStructs, errorSites));
            var cppSource = cppFailures.Apply(MethodTranspiler.GenerateCudaSource(in plan, cppFailures.Fail, cppDialect,
                out var requiredIncludesCpp, cppStructs, errorSites));
            // A kernel that names a file-local type has no copy: the user's method runs, or nothing (CURI0119)
            var managedCSharpSource = host.ManagedMode == ManagedKernelMode.Copy
                ? MethodTranspiler.GenerateManagedCSharpSource(in plan)
                : string.Empty;
            var structExports = DeviceExportEmitter.CreateStructRecords(context.SemanticModel.Compilation, cudaStructs,
                cppStructs);
            var heldRefLocalSites = HeldRefLocalSite.Collect(plan.Lowered, plan.SemanticModel, plan.Declaration);
            var cppText = NativeStackTranslator.ForKernel(context, in plan, cppSource, requiredIncludesCpp, errorSites);

            var spill = new KernelSpillScope(
                GlobalCppNames.GetKernelName(methodSymbol),
                CheckSuppressCuri5001(methodDeclaration),
                DeviceFunctionReach.GetReachedFunctionNames(methodSymbol, methodDeclaration,
                    context.SemanticModel.Compilation)
            );

            return new TranspiledKernelResult(
                header,
                host,
                cudaSource,
                cppText.Source,
                managedCSharpSource,
                ToIncludes(requiredIncludesCuda),
                cppText.Includes,
                "",
                structExports,
                cppText.ErrorSites,
                heldRefLocalSites,
                Spill: spill,
                NativeFallback: cppText.NativeFallback,
                RunsOnNativeStack: cppText.RunsOnStack
            );
        }
        catch (Exception ex)
        {
            return new TranspiledKernelResult(
                header,
                host,
                "", "", $"/*\n{ex}\n*/\n#error \"Internal Compiler Error: Check comments for details\"\n",
                default, default, ex.ToString());
        }
    }

    // The declaration whose body is transpiled, with its semantic model: the implementing declaration of a partial
    // method when the attribute is on the defining declaration, which has no body; otherwise the attributed
    // declaration itself
    internal static (MethodDeclarationSyntax Declaration, SemanticModel Model) GetBodyDeclaration(
        MethodDeclarationSyntax declaration, IMethodSymbol symbol, SemanticModel model)
    {
        if (symbol.PartialImplementationPart is { } implementation &&
            implementation.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var implementing))
        {
            return (implementing, model.Compilation.GetSemanticModel(implementing.SyntaxTree));
        }

        return (declaration, model);
    }

    private static TranspiledDeviceMethodResult? TranspileDeviceMethod(NativeStackContext context)
    {
        // A partial method without an implementing declaration has no body, and C# removes its calls
        if (context.TargetNode is not MethodDeclarationSyntax methodDeclaration ||
            context.TargetSymbol is not IMethodSymbol methodSymbol ||
            methodSymbol.IsPartialWithoutImplementation())
        {
            return null;
        }

        // A generic device function that uses its type parameters is not lowered or transpiled as it is written
        // (GenericDefinitions); the analyzer reports CURI0123 at the same name
        var compilation = context.SemanticModel.Compilation;
        if (AsyncDefinitions.IsLeftOut(methodSymbol, compilation))
        {
            return DeviceMethodResults.LeftOutAsync(methodSymbol, compilation);
        }

        if (GenericDefinitions.IsLeftOut(methodSymbol, compilation))
        {
            var (bodyDeclaration, _) = GetBodyDeclaration(methodDeclaration, methodSymbol, context.SemanticModel);
            return DeviceMethodResults.LeftOutGeneric(methodSymbol, bodyDeclaration, compilation);
        }

        try
        {
            return TranspileDeviceMethodBody(context, methodDeclaration, methodSymbol);
        }
        catch (InsufficientExecutionStackException)
        {
            var location = methodDeclaration.Identifier.GetLocation();
            var failure = new TranspileFailure(CuriusDiagnostics.MethodTooComplexToCompile, location,
                [methodSymbol.Name]);
            return DeviceMethodResults.NotTranspiled(methodSymbol, compilation, failure, default);
        }
        catch (Exception ex)
        {
            return DeviceMethodResults.InternalError(methodSymbol, compilation, ex);
        }
    }

    // The transpilation of a device function in both dialects (DeviceFunctionTexts), its frame and managed forms
    // (DeviceFunctionForms), its export records (DeviceFunctionRecords) and its native-stack C++ form
    private static TranspiledDeviceMethodResult TranspileDeviceMethodBody(NativeStackContext context,
        MethodDeclarationSyntax methodDeclaration, IMethodSymbol methodSymbol)
    {
        var compilation = context.SemanticModel.Compilation;
        var (bodyDeclaration, bodyModel) = GetBodyDeclaration(
            methodDeclaration,
            methodSymbol,
            context.SemanticModel
        );
        var plan = MethodEmissionPlan.Create(bodyDeclaration, bodyModel, isKernel: false);
        var texts = DeviceFunctionTexts.Transpile(in plan);
        var stackForm = NativeStackTranslator.TranslateDeviceStackForm(context, in plan, methodDeclaration);
        var forms = DeviceFunctionForms.Create(in plan, bodyDeclaration, methodSymbol, compilation);
        var (export, structExports) = DeviceFunctionRecords.Create(
            in plan, methodSymbol, compilation, texts, forms, in stackForm);

        var cpp = NativeStackTranslator.ForDeviceFunction(context,
            new DeviceCppText(texts.Cpp.Signature, texts.Cpp.Failures.Apply(texts.Cpp.Source), texts.Cpp.Includes,
                texts.Sites),
            in stackForm);

        return new TranspiledDeviceMethodResult(
            HostClassHeader.Create(methodSymbol.ContainingType, compilation),
            methodSymbol.Name,
            texts.Cuda.Signature,
            texts.Cuda.Failures.Apply(texts.Cuda.Source),
            cpp.Signature,
            cpp.Body,
            ToIncludes(texts.Cuda.Includes),
            ToIncludes(cpp.Includes),
            "",
            forms.FrameName,
            forms.Frames,
            forms.ManagedSource,
            export,
            structExports,
            HeldRefLocalSite.Collect(plan.Lowered, plan.SemanticModel, plan.Declaration),
            cpp.ErrorSites,
            cpp.NativeFallback);
    }

    // A struct that other assemblies can name, rendered for both dialects (StructTranspiler.IsExportedOnItsOwn), with
    // the structs that its text names; a partial struct is rendered once, from its first declaration. Each struct keeps
    // its own failures (StructSourcePart.Failed)
    private static EquatableArray<DeviceExportRecord> RenderStandaloneStruct(GeneratorSyntaxContext context)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol(context.Node) is not INamedTypeSymbol type ||
            !StructTranspiler.IsExportedOnItsOwn(type, compilation) ||
            !type.TryGetDeclaringSyntax<TypeDeclarationSyntax>(out var first) || first != context.Node)
        {
            return default;
        }

        var cudaFailures = new FailureCollector();
        var cppFailures = new FailureCollector();
        try
        {
            var cuda = StructTranspiler.RenderStandalone(type, context.SemanticModel, new CuriusCudaDialect(),
                cudaFailures.Fail);
            var cpp = StructTranspiler.RenderStandalone(type, context.SemanticModel, new StandardCppDialect(),
                cppFailures.Fail);
            return DeviceExportEmitter.CreateStructRecords(compilation, cuda, cpp);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // [WHY] Not swallowed: the record is failed in both dialects and keeps the message (InternalError), which a
            // consumer that uses the struct states in CURI0089. A struct exported on its own may be used by no device
            // code of the library, so its failure does not stop the library's build (CURI0048)
            var failed = new StructDialectText("", "", true, default, default, PartFailure.Describe(exception));
            return ImmutableArray.Create(DeviceExportEmitter.CreateStructRecord(type, compilation, failed, failed))
                .AsEquatableArray();
        }
    }

    // [assembly: GpuDeviceExport(...)] for every exported device function and struct (CuriusExportDeviceCode)
    private static void EmitDeviceExports(SourceProductionContext context, DeviceExportSet exports, GeneratorConfig config)
    {
        if (!config.ExportDeviceCode || (exports.Functions.IsDefaultOrEmpty && exports.Structs.IsDefaultOrEmpty))
        {
            return;
        }

        context.AddSource(DeviceExportEmitter.HintName,
            SourceText.From(DeviceExportEmitter.Generate(exports.Functions.AsImmutableArray(),
                exports.Structs.AsImmutableArray(), DeviceExportRecord.CurrentPreludeHash), Encoding.UTF8));
    }

    // The records of the device functions, of the structs that the kernels and device functions use, and of the structs
    // exported on their own; none when the project exports nothing
    internal static DeviceExportSet CollectDeviceExports(ImmutableArray<TranspiledDeviceMethodResult> deviceMethods,
        ImmutableArray<TranspiledKernelResult> kernelMethods,
        ImmutableArray<EquatableArray<DeviceExportRecord>> standaloneStructs,
        EquatableArray<ManagedStackDeviceForm> stackForms, bool exportDeviceCode)
    {
        if (!exportDeviceCode)
        {
            return default;
        }

        var stackFormIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var form in stackForms)
        {
            stackFormIds.Add(form.Id);
        }

        var functions = ImmutableArray.CreateBuilder<DeviceExportRecord>();
        var structs = ImmutableArray.CreateBuilder<DeviceExportRecord>();
        standaloneStructs
            .AsStackEnumerable()
            .SelectMany(static records => records
                .AsStackEnumerable()
            ).AddTo(structs);
        foreach (var method in GetDistinctDeviceMethods(deviceMethods))
        {
            if (method.Export.IsValid)
            {
                var export = stackFormIds.Contains(method.Export.Id)
                    ? method.Export with
                    {
                        Traits = method.Export.Traits with
                        {
                            ManagedStackForm = true,
                            StackOnly = method.Export.Traits is { Suspends: true, ManagedStateMachine: false } &&
                                        method.Export.Traits.FrameName.Length == 0 &&
                                        !method.Export.Cpp.Failed
                        }
                    }
                    : method.Export;
                functions.Add(export);
            }

            method.StructExports
                .AsStackEnumerable()
                .AddTo(structs);
        }

        foreach (var kernel in kernelMethods)
        {
            kernel.StructExports
                .AsStackEnumerable()
                .AddTo(structs);
        }

        return new DeviceExportSet(functions.ToImmutable().AsEquatableArray(), structs.ToImmutable().AsEquatableArray());
    }

    // The prelude and the device functions shared by every kernel, as C# constants for the JIT path
    // [WHY] The generator's own failures (CURI0048) of the device functions are reported with the shared sources of a
    // module with kernels, and also by an assembly without kernels that exports its device code: its consumers would
    // otherwise only see CURI0088 for a function that has no record
    private static void EmitSharedSources(SourceProductionContext context,
        ImmutableArray<TranspiledDeviceMethodResult> deviceMethods, ImportedDeviceCode imports, GeneratorConfig config,
        bool hasKernels, string kernelMarks)
    {
        if (!hasKernels && !config.ExportDeviceCode)
        {
            return;
        }

        var distinctDeviceMethods = GetDistinctDeviceMethods(deviceMethods);
        foreach (var method in distinctDeviceMethods)
        {
            ReportInternalError(context, method.InternalError);
        }

        if (!hasKernels)
        {
            return;
        }

        if (!config.EmitSource)
        {
            return;
        }

        // The device code of other assemblies comes first; the JIT path compiles the same text as the AOT artifact
        var commonDeviceSource = imports.Source +
                                 NativeModuleAssembler.AssembleDeviceSource(distinctDeviceMethods, config.IsCuda);
        var preludeSource = NativeModuleAssembler.GetPreludeSource(in config, commonDeviceSource + " " + kernelMarks);

        using var preludeWriter = new SourceWriter();
        preludeWriter.AppendGeneratedFileHeader(enableNullable: false);
        preludeWriter.AppendLine("namespace Kassyi.Curius.Generated");
        using (preludeWriter.Scope())
        {
            preludeWriter.AppendGeneratedCodeAttributes();
            preludeWriter.AppendLine($"internal static class {config.SharedPreludeClassName}");
            using (preludeWriter.Scope())
            {
                preludeWriter.Append("public const string Source = @\"");
                preludeWriter.AppendVerbatimLiteral(preludeSource);
                preludeWriter.AppendLine("\";");
            }
        }

        context.AddSource($"{config.SharedPreludeClassName}.g.cs",
            SourceText.From(preludeWriter.ToString(), Encoding.UTF8));

        using var deviceWriter = new SourceWriter();
        deviceWriter.AppendGeneratedFileHeader(enableNullable: false);
        deviceWriter.AppendLine("namespace Kassyi.Curius.Generated");
        using (deviceWriter.Scope())
        {
            deviceWriter.AppendGeneratedCodeAttributes();
            deviceWriter.AppendLine($"internal static class {config.SharedDeviceCodeClassName}");
            using (deviceWriter.Scope())
            {
                deviceWriter.Append("public const string Source = @\"");
                deviceWriter.AppendVerbatimLiteral(commonDeviceSource);
                deviceWriter.AppendLine("\";");
            }
        }

        context.AddSource($"{config.SharedDeviceCodeClassName}.g.cs",
            SourceText.From(deviceWriter.ToString(), Encoding.UTF8));
    }

    // The wrapper of one kernel class. KernelClassAnalyzer reports the overloads and structs that it leaves out (CURI0059,
    // CURI0058)
    private static void EmitKernelClass(SourceProductionContext context, KernelClassModel model, HostEmitOptions options)
    {
        foreach (var kernel in model.Kernels)
        {
            ReportInternalError(context, kernel.InternalError);
        }

        var wrapperSource = WrapperEmitter.GenerateKernelExtensions(model, options.Config, options.ModuleName);
        context.AddSource(model.Class.HintName, SourceText.From(wrapperSource, Encoding.UTF8));
    }

    // The managed fallback runs the state machines of the device functions that may suspend and the managed versions of
    // those that expand an operator macro (#711); they are emitted into the partial class that declares each function.
    // [WHY] An assembly that exports its device code emits them whatever its dialect and whether it has kernels: the
    // managed fallback of a consumer on the CPU dialect calls them (DeviceExportRecord.ManagedStateMachine and
    // ManagedVersion, cross-assembly-device-code.md §3.7)
    private static void EmitDeviceStateMachines(SourceProductionContext context, DeviceStateMachineGroup group,
        GeneratorConfig config, bool hasKernels, bool referencesStackLinq)
    {
        if (!config.ExportDeviceCode && (!hasKernels || config.IsCuda))
        {
            return;
        }

        if (ManagedStackPipeline.DeviceSources(group, config) is not { } sources)
        {
            return;
        }

        context.AddSource(group.Class.HintName[..^".g.cs".Length] + ".DeviceStateMachines.g.cs",
            SourceText.From(WrapperEmitter.GenerateDeviceStateMachines(group.Class, sources, referencesStackLinq),
                Encoding.UTF8));
    }

    // The holder classes of the struct members that the managed fallback calls (ManagedMemberHolders); the gate is the one
    // of the state machines of the device functions, which call them
    private static void EmitManagedMemberHolders(SourceProductionContext context,
        EquatableArray<ManagedMemberSource> holders, GeneratorConfig config, bool hasKernels)
    {
        if (!config.ExportDeviceCode && (!hasKernels || config.IsCuda))
        {
            return;
        }

        foreach (var holder in holders)
        {
            context.AddSource(holder.HintName, SourceText.From(holder.Text, Encoding.UTF8));
        }
    }

    private static bool ReferencesAssembly(Compilation compilation, string assemblyName)
    {
        foreach (var identity in compilation.ReferencedAssemblyNames)
        {
            if (string.Equals(identity.Name, assemblyName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // The sites of the throws of the device functions of the module and of the functions it imports
    private static EquatableArray<ErrorSiteEntry> CollectThrowSites(
        ImmutableArray<TranspiledDeviceMethodResult> deviceMethods, ImportedDeviceCode imports)
    {
        var sites = ImmutableArray.CreateBuilder<ErrorSiteEntry>();
        foreach (var method in GetDistinctDeviceMethods(deviceMethods))
        {
            if (!method.ErrorSites.IsDefaultOrEmpty)
            {
                sites.AddRange(method.ErrorSites);
            }
        }

        if (!imports.ErrorSites.IsDefaultOrEmpty)
        {
            sites.AddRange(imports.ErrorSites);
        }

        return sites.ToImmutable().AsEquatableArray();
    }

    // The device code of other assemblies that the kernels and device functions of the module reach
    private static ImportedDeviceCode ResolveImports(EquatableArray<ImportedDeviceRecord> deviceImports,
        ImmutableArray<TranspiledKernelResult> kernelMethods,
        ImmutableArray<TranspiledDeviceMethodResult>.Builder deviceMethods, bool isCuda, bool onStacks)
    {
        if (deviceImports.IsDefaultOrEmpty)
        {
            return new ImportedDeviceCode("", default, default);
        }

        var texts = ImmutableArray.CreateBuilder<string>(kernelMethods.Length + deviceMethods.Count * 2);
        kernelMethods
            .AsStackEnumerable()
            .Select(isCuda, static (kernel, cuda) => kernel.GetSource(cuda))
            .AddTo(texts);
        foreach (var method in deviceMethods)
        {
            texts.Add(method.GetSignature(isCuda));
            texts.Add(method.GetBody(isCuda));
        }

        return DeviceImportAssembler.Resolve(deviceImports, isCuda, onStacks, texts);
    }

    // The module context: on CUDA the class that loads the fatbin and warms up every kernel's function pointer, on the
    // CPU the class that holds the path of the native library
    private static void EmitModuleContext(SourceProductionContext context, EquatableArray<KernelWarmup> warmups,
        HostEmitOptions options, bool hasKernels)
    {
        if (!hasKernels)
        {
            return;
        }

        var contextSource = options.Config.IsCuda
            ? CudaHostLaunchEmitter.GenerateModuleContextClass(options.ModuleName, warmups)
            : CpuHostLaunchEmitter.GenerateModuleContextClass(options.ModuleName);
        context.AddSource($"{AotModuleNames.GetModuleContextName(options.ModuleName)}.g.cs",
            SourceText.From(contextSource, Encoding.UTF8));
    }

    private static ImmutableArray<TranspiledDeviceMethodResult>.Builder GetDistinctDeviceMethods(
        ImmutableArray<TranspiledDeviceMethodResult> deviceMethods) =>
        NativeModuleAssembler.GetDistinctDeviceMethods(deviceMethods);

    // The generator reports its own failure (CURI0048) and the ref locals that only the lowering finds
    // (ReportHeldRefLocals); the analyzers report the user's errors, and a construct the transpiler could not emit is
    // stated in the output as #error
    private static void ReportInternalError(SourceProductionContext context, string internalError)
    {
        if (internalError.Length > 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(CuriusDiagnostics.InternalCompilerError, Location.None, internalError));
        }
    }

    internal static EquatableArray<string> ToIncludes(HashSet<string> includes)
    {
        var builder = ImmutableArray.CreateBuilder<string>(includes.Count);
        includes
            .AsStackEnumerable()
            .AddTo(builder);
        return builder.MoveToImmutable().AsEquatableArray();
    }

    private static void EmitTypeKeyedSitesRegistration(SourceProductionContext context, EquatableArray<ulong> sites)
    {
        if (sites.IsDefaultOrEmpty)
        {
            return;
        }

        using var writer = new SourceWriter();
        writer.AppendGeneratedFileHeader(enableNullable: true);
        writer.AppendLine("namespace Kassyi.Curius.Generated");
        using (writer.Scope())
        {
            writer.AppendLine("internal static class CuriusTypeKeyedSharedMemorySitesRegistration");
            using (writer.Scope())
            {
                writer.AppendLine("#pragma warning disable CA2255");
                writer.AppendLine("[global::System.Runtime.CompilerServices.ModuleInitializer]");
                writer.AppendLine("internal static void RegisterTypeKeyedSharedMemorySites()");
                using (writer.Scope())
                {
                    writer.AppendLine($"{ManagedNames.Context}.RegisterTypeKeyedSites([");
                    foreach (var site in sites)
                    {
                        writer.AppendLine($"0x{site:x16}UL,");
                    }
                    writer.AppendLine("]);");
                }
            }
        }

        context.AddSource("CuriusSharedTypeKeyedSites.g.cs",
            SourceText.From(writer.ToString(), Encoding.UTF8));
    }

    private static uint? ParseNativeStackBytes(string? value)
    {
        var span = value.AsSpan().Trim();
        if (span.Length is < 6 or > 10 || span[0] == '0')
        {
            return null;
        }

        ulong parsed = 0;
        for (int i = 0; i < span.Length; i++)
        {
            uint digit = (uint)(span[i] - '0');
            if (digit > 9u)
            {
                return null;
            }

            parsed = parsed * 10u + digit;
        }

        return parsed is >= 131072ul and <= 1073741824ul && parsed % 65536ul == 0ul
            ? (uint)parsed
            : null;
    }
}
