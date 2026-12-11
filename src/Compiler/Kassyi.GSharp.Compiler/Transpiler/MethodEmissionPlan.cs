using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Managed;
using Kassyi.GSharp.Compiler.Ir.Bodies;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// The classification and the lowered state machine of one method, shared by the CUDA, CPU C++ and managed C# outputs.
/// </summary>
/// <remarks>
/// <see cref="Create"/> is the only place that decides whether a device function suspends and the only place that decides
/// to lower a method, so every output sees the same decision and the method is lowered at most once. The lowering runs
/// when an output first needs the state machine, so a caller that emits only for hardware threads
/// (<see cref="TranspilerFailureCheck"/>) never lowers. The generator reads <see cref="Lowered"/> of every kernel and
/// device function, for GSH0003 and GSH0039 and for GSH0121 (<see cref="ChainedLabelJumpChecks"/>). A plan lives within
/// one generator transform or analyzer callback; it is not part of the incremental pipeline models.
/// </remarks>
internal readonly struct MethodEmissionPlan
{
    private readonly DeferredLowering? _lowering;

    // Shared by the copies of the plan like the lowering, so each route lowers the method to the IR once; null when
    // no IR route was asked for when the plan was made
    private readonly IrBodyCache? _irBodyCache;
    private readonly IrManagedBodyCache? _managedBodyCache;
    private readonly IrRouteRequest _irRoutes;

    private MethodEmissionPlan(MethodDeclarationSyntax declaration, SemanticModel semanticModel, MethodEmissionKind kind,
        IMethodSymbol? symbol, DeferredLowering? lowering, bool isGpuKernelEntry, bool hasAutoResult,
        KernelTwoFormsPlan twoFormsPlan = default, IrBodyCache? irBodyCache = null,
        IrRouteRequest irRoutes = IrRouteRequest.None, IrManagedBodyCache? managedBodyCache = null)
    {
        Declaration = declaration;
        SemanticModel = semanticModel;
        Kind = kind;
        Symbol = symbol;
        _lowering = lowering;
        IsGpuKernelEntry = isGpuKernelEntry;
        HasAutoResult = hasAutoResult;
        TwoFormsPlan = twoFormsPlan;
        _irBodyCache = irBodyCache;
        _managedBodyCache = managedBodyCache;
        _irRoutes = irRoutes;
    }

    // Shared by the copies of the plan (it is passed by value), so the method is lowered once for each form
    // The owner is the symbol of the declaration, kernel or device function, whose written parameters live in the frame
    private sealed class DeferredLowering(MethodDeclarationSyntax declaration, SemanticModel semanticModel,
        IMethodSymbol owner, bool isDeviceFunction)
    {
        private LoweredStateMachine? _lowered;
        private StackLoweredBody? _stackBody;

        public LoweredStateMachine Value =>
            _lowered ??= AstLoweringPipeline.Lower(declaration, semanticModel, owner, isDeviceFunction);

        // Shared with the native stack eligibility, which lowers the same body first (StackBodies)
        public StackLoweredBody StackBody =>
            _stackBody ??= StackBodies.Get(declaration, semanticModel, owner, isDeviceFunction).GetBody();
    }

    public MethodDeclarationSyntax Declaration { get; }

    public SemanticModel SemanticModel { get; }

    public MethodEmissionKind Kind { get; }

    /// <summary>
    /// The declared method. Never <see langword="null"/> when <see cref="Lowered"/> is set.
    /// </summary>
    public IMethodSymbol? Symbol { get; }

    /// <summary>
    /// The state machine of a kernel with a body, or of a <see cref="MethodEmissionKind.SuspendingDeviceFunction"/>;
    /// <see langword="null"/> otherwise. The dialects with hardware threads do not use it. Reading it lowers the method the
    /// first time.
    /// </summary>
    public LoweredStateMachine? Lowered => _lowering?.Value;

    /// <summary>
    /// The body for the CPU stack models, with the reconvergence regions of a method that reaches
    /// <c>Warp.ActiveMask()</c> where <see cref="Lowered"/> puts them
    /// (<see cref="AstLoweringPipeline.LowerForStack"/>), for the same methods as <see cref="Lowered"/>.
    /// Reading it lowers the method for the stacks the first time, apart from <see cref="Lowered"/>, so an output
    /// that reads only one of them pays for one lowering.
    /// </summary>
    public StackLoweredBody? StackBody => _lowering?.StackBody;

    /// <summary>The method has <c>[GpuKernel]</c>.</summary>
    public bool IsGpuKernelEntry { get; }

    /// <summary>The plan for two-form emission (by-value and by-address) of kernels with aliasing in parameters.</summary>
    public KernelTwoFormsPlan TwoFormsPlan { get; }

    /// <summary>
    /// The method is a <c>[GpuKernel]</c> that returns a value, which each thread writes into the auto result buffer.
    /// </summary>
    public bool HasAutoResult { get; }

    /// <summary>
    /// The method is a device function that does not suspend and gets a managed version, which the managed bodies G#
    /// emits call instead of it (<see cref="ManagedVersionAnalysis.HasManagedVersion"/>, #711). The C++ outputs do not
    /// read it.
    /// </summary>
    public bool HasManagedVersion =>
        Kind is MethodEmissionKind.DeviceFunction or MethodEmissionKind.Iterator && Symbol is { } symbol &&
        Declaration.HasBody() && ManagedVersionAnalysis.HasManagedVersion(symbol, SemanticModel.Compilation);

    /// <summary>The method returns <see langword="void"/>; <see langword="false"/> when it has no symbol.</summary>
    public bool ReturnsVoid => Symbol is { ReturnType.SpecialType: SpecialType.System_Void };

    /// <summary>The state machine that <paramref name="dialect"/> emits for this method, if any.</summary>
    public LoweredStateMachine? GetLoweredFor(ITranspilerDialect dialect) =>
        dialect.EmulatesThreadsWithStateMachine() ? Lowered : null;

    /// <summary>Whether <paramref name="dialect"/> emits this method as a suspending device function with a frame.</summary>
    public bool IsSuspendingOn(ITranspilerDialect dialect) =>
        Kind == MethodEmissionKind.SuspendingDeviceFunction && dialect.EmulatesThreadsWithStateMachine();

    /// <summary>Whether an IR route was asked for when the plan was made, for a method that has a body.</summary>
    public bool AsksForIrRoutes => _irBodyCache != null;

    /// <summary>
    /// Whether the body of the method is the one its declaration holds, written as it is: not a state machine, not a
    /// lowered tree and not the stack body of a method that reaches <c>Warp.ActiveMask()</c>.
    /// </summary>
    public bool WritesDeclaredBody(CppBodyProfile profile) =>
        Symbol != null && Declaration.HasBody() && Kind != MethodEmissionKind.Iterator &&
        GetLoweredFor(profile.Dialect) == null && StackWarpEmitter.GetActiveMaskBody(in this, profile.Dialect) == null;

    /// <summary>
    /// Whether the method is one the route of <paramref name="profile"/> may write from the IR: a device function that
    /// is written as its declaration holds it. The plain native route takes the device functions that do not suspend.
    /// The CUDA route takes the ones that suspend as well, which are ordinary functions there, but not a function that
    /// reaches a dynamic <c>SharedMemory&lt;T&gt;</c>, whose signature takes the hidden table of regions. The stack
    /// native route takes only the kernels that run on one stack per thread and whose only split is a block barrier
    /// statement; no other route takes a kernel.
    /// </summary>
    public bool IsInIrPopulation(CppBodyProfile profile)
    {
        if (profile.Route == IrBodyRoute.NativeStack)
        {
            return IsStackKernelInIrPopulation(profile);
        }

        // The kind comes before the body: asking whether a suspending function of the plain native route is written
        // as declared would lower it to a state machine
        var kindIsInRoute = profile.Route switch
        {
            IrBodyRoute.NativePlain => Kind == MethodEmissionKind.DeviceFunction,
            IrBodyRoute.Cuda =>
                Kind is MethodEmissionKind.DeviceFunction or MethodEmissionKind.SuspendingDeviceFunction,
            _ => false
        };
        if (IsGpuKernelEntry || !kindIsInRoute || !WritesDeclaredBody(profile) || Symbol is not { } symbol)
        {
            return false;
        }

        return profile.Route != IrBodyRoute.Cuda ||
               !DynamicSharedMemoryEmitter.TakesTable(symbol, profile.Dialect, SemanticModel.Compilation);
    }

    // A block-bodied kernel entry that the stack model runs with no obstacle and that has no by-address second form,
    // written as its declaration holds it
    private bool IsStackKernelInIrPopulation(CppBodyProfile profile) =>
        Kind == MethodEmissionKind.Kernel && IsGpuKernelEntry && Symbol is { } symbol && Declaration.Body != null &&
        !TwoFormsPlan.HasTwoForms &&
        NativeStackEligibility.Classify(symbol, Declaration, SemanticModel) == NativeStackObstacle.None &&
        WritesDeclaredBody(profile);

    /// <summary>
    /// The IR body that the route of <paramref name="profile"/> writes in place of the declaration, or
    /// <see langword="null"/> when the syntax route writes the method: no IR route was asked for when the plan was
    /// made, the route is not asked for, the method is not in the population of the route
    /// (<see cref="IsInIrPopulation"/>) or the IR has no body for it.
    /// </summary>
    public IrBody? GetIrBodyFor(CppBodyProfile profile)
    {
        if (_irBodyCache is not { } cache || !IrRouteSwitch.Includes(_irRoutes, profile.Route) ||
            !IsInIrPopulation(profile))
        {
            return null;
        }

        return cache.For(profile).Body;
    }

    /// <summary>Whether the route of <paramref name="profile"/> writes the method from the IR.</summary>
    public bool UsesIr(CppBodyProfile profile) => GetIrBodyFor(profile) != null;

    /// <summary>
    /// The method is one whose managed body the managed route may write from the IR: a device function that gets a
    /// managed version (<see cref="HasManagedVersion"/>). The managed bodies of the other methods are the declarations
    /// as they are, or the kernel launchers, which the syntax route writes.
    /// </summary>
    public bool IsInManagedIrPopulation => Kind == MethodEmissionKind.DeviceFunction && HasManagedVersion;

    /// <summary>
    /// The result of lowering the method for the managed route, or <see langword="null"/> when the managed route was
    /// not asked for when the plan was made or the method is not in its population
    /// (<see cref="IsInManagedIrPopulation"/>). Nothing is lowered then.
    /// </summary>
    internal IrManagedBodyResult? GetManagedIrResult(ManagedBodyProfile profile)
    {
        if (_irBodyCache is not { } cache || _managedBodyCache is not { } managedCache ||
            !IrRouteSwitch.Includes(_irRoutes, IrBodyRoute.Managed) || !IsInManagedIrPopulation)
        {
            return null;
        }

        return managedCache.For(profile, cache.Front);
    }

    /// <summary>The IR body of the managed route, or <see langword="null"/> when it has none.</summary>
    internal IrManagedBody? GetManagedIrBody(ManagedBodyProfile profile) => GetManagedIrResult(profile)?.Body;

    /// <summary>
    /// The by-value parameters that the state machine copies into its frame, as symbols of the method, in the order of
    /// <see cref="LoweredStateMachine.CopiedParameters"/>.
    /// </summary>
    public ImmutableArray<IParameterSymbol> GetCopiedParameters(LoweredStateMachine lowered)
    {
        var parameters = ImmutableArray.CreateBuilder<IParameterSymbol>(lowered.CopiedParameters.Count);
        if (Symbol == null)
        {
            return parameters.ToImmutable();
        }

        lowered.CopiedParameters
            .AsStackEnumerable()
            .Do(
                (Method: Symbol, Result: parameters),
                static (name, s) => s.Method.Parameters
                    .AsStackEnumerable()
                    .AddIf(s.Result, name, static (parameter, target) => parameter.Name == target)
            );

        return parameters.ToImmutable();
    }

    /// <summary>Classifies <paramref name="declaration"/> and lowers it when one of the outputs needs a state machine.</summary>
    /// <param name="declaration">The method to emit.</param>
    /// <param name="semanticModel">The semantic model of the compilation that contains the method.</param>
    /// <param name="isKernel">
    /// <see langword="true"/> to emit the method as a kernel entry point; <see langword="false"/> to emit it as a device
    /// function.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="declaration"/> or <paramref name="semanticModel"/> is <see langword="null"/>.
    /// </exception>
    public static MethodEmissionPlan Create(MethodDeclarationSyntax declaration, SemanticModel semanticModel, bool isKernel)
    {
        var plan = CreateWithoutIr(declaration, semanticModel, isKernel);

        // The routes are read here, once: a plan made inside a request keeps them after the request ends
        var routes = IrRouteSwitch.RequestedRoutes(declaration.SyntaxTree);
        if (routes == IrRouteRequest.None || plan.Symbol is not { } symbol || !declaration.HasBody())
        {
            return plan;
        }

        return new MethodEmissionPlan(declaration, semanticModel, plan.Kind, symbol, plan._lowering,
            plan.IsGpuKernelEntry, plan.HasAutoResult, plan.TwoFormsPlan,
            new IrBodyCache(symbol, semanticModel.Compilation), routes, new IrManagedBodyCache());
    }

    private static MethodEmissionPlan CreateWithoutIr(MethodDeclarationSyntax declaration,
        SemanticModel semanticModel, bool isKernel)
    {
        if (declaration is null)
        {
            throw new ArgumentNullException(nameof(declaration));
        }

        if (semanticModel is null)
        {
            throw new ArgumentNullException(nameof(semanticModel));
        }

        var symbol = semanticModel.GetDeclaredSymbol<IMethodSymbol>(declaration);
        var isGpuKernelEntry = symbol != null && symbol.HasAttribute(KnownAttributes.GpuKernel);
        var hasAutoResult = isGpuKernelEntry && symbol is { ReturnType.SpecialType: not SpecialType.System_Void };

        if (isKernel)
        {
            // A kernel entry always has a symbol; the null test only narrows it
            var kernelLowering = isGpuKernelEntry && symbol != null && declaration.HasBody()
                ? new DeferredLowering(declaration, semanticModel, symbol, isDeviceFunction: false)
                : null;
            var twoFormsPlan = KernelTwoFormsPlan.Empty;
            if (isGpuKernelEntry && symbol != null)
            {
                var paramBuilder = ImmutableArray.CreateBuilder<KernelParameterShape>(symbol.Parameters.Length);
                symbol.Parameters
                    .AsStackEnumerable()
                    .Select(parameter => KernelParameterShape.Classify(parameter, semanticModel))
                    .AddTo(paramBuilder);
                twoFormsPlan = KernelTwoFormsPlan.Create(GlobalCppNames.GetKernelName(symbol), paramBuilder.MoveToImmutable().AsEquatableArray());
            }

            return new MethodEmissionPlan(declaration, semanticModel, MethodEmissionKind.Kernel, symbol, kernelLowering,
                isGpuKernelEntry, hasAutoResult, twoFormsPlan);
        }

        if (symbol != null && declaration.HasBody() &&
            IteratorTypeResolver.IsDeviceIteratorMethod(symbol) &&
            !IteratorTypeResolver.IsRecursiveIterator(symbol, semanticModel.Compilation))
        {
            return new MethodEmissionPlan(declaration, semanticModel, MethodEmissionKind.Iterator, symbol,
                lowering: null, isGpuKernelEntry, hasAutoResult);
        }

        if (symbol == null || !declaration.HasBody() ||
            !SuspensionAnalysis.RequiresStateMachine(symbol, semanticModel.Compilation))
        {
            return new MethodEmissionPlan(declaration, semanticModel, MethodEmissionKind.DeviceFunction, symbol, null,
                isGpuKernelEntry, hasAutoResult);
        }

        return new MethodEmissionPlan(declaration, semanticModel, MethodEmissionKind.SuspendingDeviceFunction, symbol,
            new DeferredLowering(declaration, semanticModel, symbol, isDeviceFunction: true), isGpuKernelEntry,
            hasAutoResult);
    }
}

