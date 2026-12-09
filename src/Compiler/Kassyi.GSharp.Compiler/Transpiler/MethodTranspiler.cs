using Kassyi.GSharp.Compiler.Transpiler.Frames;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Provides high-level compilation services to transpile C# method and GPU kernel declarations into CUDA C++ source definitions or forward declarations.
/// Acts as a unified facade coordinating specialized transpilers for signatures, bodies, host launchers, and managed state machines.
/// </summary>
/// <remarks>
/// <para><b>Performance:</b> Utilizes pooled syntax walkers and string builders to achieve near zero-allocation transpilation.</para>
/// <para><b>Thread Safety:</b> All static methods in this class are thread-safe and can be invoked concurrently across multiple compilation workers.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler-time execution). Cannot be invoked within GPU kernels.</para>
/// </remarks>
public static class MethodTranspiler
{
    /// <summary>
    /// Transpiles a C# method declaration into a complete target dialect (CUDA C++ / host C++) implementation string,
    /// including dependent struct definitions, parameter qualifiers, and the method body.
    /// </summary>
    /// <param name="methodDecl">The Roslyn method declaration syntax node to transpile.</param>
    /// <param name="semanticModel">The semantic model bound to the compilation containing the method.</param>
    /// <param name="reportFailure">
    /// An optional callback that receives the constructs that could not be emitted (<see cref="TranspileFailure"/>); the
    /// transpiler reports no diagnostics itself.
    /// </param>
    /// <param name="isDevice">
    /// <see langword="true"/> to emit a device-side function (<c>__device__</c>); 
    /// <see langword="false"/> to emit a kernel entry point (<c>extern "C" __global__</c>).
    /// </param>
    /// <param name="dialect">
    /// The target language dialect to use for code generation. If <see langword="null"/>, defaults to <see cref="GSharpCudaDialect"/>.
    /// </param>
    /// <param name="requiredIncludes">
    /// When this method returns, contains the set of header include directives required by the emitted code.
    /// </param>
    /// <returns>
    /// A string containing the complete emitted source code, including topologically sorted struct dependencies and the function definition.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="methodDecl"/> or <paramref name="semanticModel"/> is <see langword="null"/>.
    /// </exception>
    public static string GenerateCudaSource(MethodDeclarationSyntax methodDecl, SemanticModel semanticModel,
        Action<TranspileFailure>? reportFailure, bool isDevice,
        ITranspilerDialect dialect, out HashSet<string> requiredIncludes) =>
        GenerateCudaSource(MethodEmissionPlan.Create(methodDecl, semanticModel, isKernel: !isDevice), reportFailure,
            dialect, out requiredIncludes);

    /// <summary>
    /// Transpiles the method of <paramref name="plan"/> into a complete target dialect implementation string, including
    /// dependent struct definitions, parameter qualifiers, and the method body.
    /// </summary>
    /// <param name="plan">The classified and, where needed, lowered method.</param>
    /// <param name="reportFailure">An optional callback that receives the constructs that could not be emitted (<see cref="TranspileFailure"/>).</param>
    /// <param name="dialect">The target language dialect to use for code generation.</param>
    /// <param name="requiredIncludes">
    /// When this method returns, contains the set of header include directives required by the emitted code.
    /// </param>
    /// <param name="structSources">
    /// When given, receives each struct definition and <c>Dispose</c> definition written in front of the method, one by
    /// one (a device code export records them apart from the function). The returned text is the same either way.
    /// </param>
    /// <param name="errorSites">The error site table to register runtime trap sites, or null.</param>
    /// <param name="throwSites">
    /// The table for the <c>throw</c> statements of a device function, which has no <paramref name="errorSites"/>, or
    /// null.
    /// </param>
    internal static string GenerateCudaSource(in MethodEmissionPlan plan, Action<TranspileFailure>? reportFailure,
        ITranspilerDialect dialect, out HashSet<string> requiredIncludes, StructSourceCollector? structSources = null,
        ErrorSiteTable? errorSites = null, ErrorSiteTable? throwSites = null)
    {
        if (plan.Kind == MethodEmissionKind.Iterator)
        {
            ReportStandaloneIterator(in plan, reportFailure, dialect);
            requiredIncludes = [];
            return "";
        }

        using var session = TranspilationSession.Begin(in plan, reportFailure, dialect);
        if (session.ErrorMessage != null)
        {
            requiredIncludes = [];
            return session.ErrorMessage;
        }

        ref var context = ref session.Context;
        context.Emitter.ErrorSites = errorSites;
        context.Emitter.ThrowSites = throwSites;
        context.Emitter.CurrentMemberName = plan.Symbol?.Name;
        requiredIncludes = context.Emitter.RequiredIncludes;
        context.Emitter.IsSuspendingDeviceFunction = plan.IsSuspendingOn(dialect);
        context.Emitter.StackWarp = StackWarpEmitter.GetFrame(in plan, dialect);
        var activeMaskBody = StackWarpEmitter.GetActiveMaskBody(in plan, dialect);

        var lowered = plan.GetLoweredFor(dialect);
        context.Emitter.IteratorExpansionCounter = lowered?.RegionCount ?? 0;
        var resumeLocals = ImmutableArray<ResumeLocal>.Empty;
        StateMachineFrame? frame = null;
        if (lowered != null)
        {
            frame = LoweredFrameBuilder.BuildNative(lowered, in plan, context.Emitter.Dialect);
            (lowered, resumeLocals) = ResumeLocalEmitter.Separate(lowered, in plan, context.Emitter.Dialect);
        }

        using var mainWriter = new SourceWriter();
        using var bodyWriter = new SourceWriter();
        using var disposeWriter = new SourceWriter();

        context.Emitter.Writer = bodyWriter;
        DynamicSharedMemoryEmitter.BeginMethod(in plan, ref context);
        ReadOnlySpan<KernelFormKind> forms = context.Emitter.Dialect.IsCuda && context.Emitter.TwoFormsPlan.HasTwoForms
            ? [KernelFormKind.ByValue, KernelFormKind.ByAddress]
            : [KernelFormKind.ByValue];

        for (var i = 0; i < forms.Length; i++)
        {
            if (i > 0)
            {
                bodyWriter.AppendLine();
                context.Emitter.ResetMethodCounters();
            }

            context.Emitter.CurrentKernelForm = forms[i];
            if (!TryWriteOneForm(in plan, lowered, frame, resumeLocals, activeMaskBody, ref context, out var failure))
            {
                requiredIncludes = [];
                return failure;
            }
        }

        context.Emitter.CurrentKernelForm = KernelFormKind.ByValue;

        // The struct members and Dispose bodies written below have no table of dynamic shared memory regions
        context.Emitter.DynamicSharedMemorySlotScope = null;

        if (plan.Kind == MethodEmissionKind.Kernel && !context.Emitter.Dialect.IsCuda)
        {
            HostLauncherTranspiler.WriteCpuLauncher(in plan, lowered?.ContextFields, ref context);
        }

        WriteStructsAndDisposes(mainWriter, disposeWriter, structSources, ref context);
        return mainWriter + disposeWriter.ToString() + bodyWriter.ToString();
    }

    // An iterator is inlined into its consumer and emits nothing itself. It is still transpiled once into a discarded
    // writer, so that what it cannot emit is reported; its consumer passes the table of dynamic shared memory regions on.
    private static void ReportStandaloneIterator(in MethodEmissionPlan plan, Action<TranspileFailure>? reportFailure,
        ITranspilerDialect dialect)
    {
        if (reportFailure == null || plan.Declaration.Body == null || plan.Symbol == null)
        {
            return;
        }

        using var iteratorSession = TranspilationSession.Begin(in plan, reportFailure, dialect);
        if (iteratorSession.ErrorMessage != null)
        {
            return;
        }

        using var dummyWriter = new SourceWriter();
        ref var iteratorContext = ref iteratorSession.Context;
        iteratorContext.Emitter.Writer = dummyWriter;
        DynamicSharedMemoryEmitter.BeginMethod(in plan, ref iteratorContext);
        var expanded = IteratorInliner.ExpandStandalone(
            plan.Declaration,
            plan.Symbol,
            new IteratorExpansionContext(plan.SemanticModel, dialect, iteratorContext.Reporter),
            ref iteratorContext.Emitter.Counters.IteratorExpansion,
            ref iteratorContext.Emitter.Counters.ArgumentTemp);

        try
        {
            iteratorContext.Visitor.Visit(expanded);
        }
        catch (InsufficientExecutionStackException)
        {
            var location = plan.Declaration.Identifier.GetLocation();
            iteratorContext.Reporter.Fail(
                GSharpDiagnostics.MethodTooComplexToCompile,
                location,
                plan.Declaration.Identifier.ValueText);
        }
    }

    // The frame struct of a state machine (a plan with one always has a symbol), then the signature of the function
    private static void WriteStateMachineHeader(in MethodEmissionPlan plan, LoweredStateMachine? lowered,
        StateMachineFrame? frame, ref TranspileContext context)
    {
        var isSuspendingDevice = context.Emitter.IsSuspendingDeviceFunction;
        if (lowered != null && plan.Symbol is { } loweredSymbol)
        {
            var prefix = isSuspendingDevice
                ? GSharpInternalNames.SuspendingCall.FrameTypePrefix
                : GSharpInternalNames.Kernel.ContextPrefix;
            var frameName = GlobalCppNames.GetKernelDerivedName(prefix, loweredSymbol);
            WriteContextStruct(frameName, frame ?? throw MissingFrame(), in plan, isSuspendingDevice, ref context);
        }

        if (isSuspendingDevice && lowered != null && plan.Symbol is { } suspendingSymbol)
        {
            MethodSignatureTranspiler.WriteSuspendingDeviceSignature(
                plan.Declaration, suspendingSymbol, lowered.CopiedParameters, ref context);
        }
        else
        {
            MethodSignatureTranspiler.WriteMethodSignature(in plan, lowered != null, ref context,
                lowered?.CopiedParameters);
        }
    }

    // The Dispose definitions into disposeWriter, then the struct definitions into mainWriter, each also recorded into
    // structSources when it is given
    private static void WriteStructsAndDisposes(SourceWriter mainWriter, SourceWriter disposeWriter,
        StructSourceCollector? structSources, ref TranspileContext context)
    {
        // Before the structs: a Dispose body can use more of them
        context.Emitter.Writer = disposeWriter;
        UsingTranspiler.WriteDisposeDefinitions(ref context, structSources?.Disposes);

        // After the Dispose parts, which an export cuts off the front of the text: these stay with the method's text
        SortComparisonMembers.WriteDefinitions(ref context);

        context.Emitter.Writer = mainWriter;
        foreach (var group in StructOrdering.GetEmissionGroups(ref context))
        {
            // [WHY] The three stages of a cycle of bodies are recorded as the definition of each struct with its bodies
            // apart (StructSourcePart.DeferredText); an export does not record them yet
            if (group.DefersBodies)
            {
                WriteDeferredGroup(group, ref context, structSources);
                continue;
            }

            foreach (var structSym in group.Structs)
            {
                if (structSources == null)
                {
                    StructTranspiler.WriteStructDefinition(structSym, ref context);
                    continue;
                }

                var part = StructTranspiler.WriteDefinitionPart(structSym, ref context, isolate: false);
                mainWriter.Append(part.Text);
                structSources.Definitions.Add(part);
            }
        }

        // The structs that the definitions name (a constructor's parameter, an operator's result) without the method
        // defining them, for the export only
        if (structSources != null)
        {
            StructTranspiler.WriteDiscoveredDefinitions(ref context, structSources);
        }
    }

    // struct <name>; for each struct of the cycle, then each definition with its member functions only declared, then
    // each struct's bodies (StructEmissionGroup.DefersBodies)
    private static void WriteDeferredGroup(in StructEmissionGroup group, ref TranspileContext context,
        StructSourceCollector? structSources)
    {
        var writer = context.Emitter.Writer;
        if (structSources == null)
        {
            foreach (var structSym in group.Structs)
            {
                writer.Append("struct ").AppendFullyQualifiedCppName(structSym).AppendLine(";");
            }

            foreach (var structSym in group.Structs)
            {
                StructTranspiler.WriteStructDefinition(structSym, ref context, StructBodyPlacement.Declaration);
            }

            foreach (var structSym in group.Structs)
            {
                StructTranspiler.WriteStructDefinition(structSym, ref context, StructBodyPlacement.Definition);
            }

            return;
        }

        // [WHY] The forward declarations belong to the text of each recorded struct, so that the parts add up to the text
        // written in front of the method (the function record cuts that prefix off)
        using var forwards = new SourceWriter();
        foreach (var structSym in group.Structs)
        {
            forwards.Append("struct ").AppendFullyQualifiedCppName(structSym).AppendLine(";");
        }

        var definitions = new List<StructSourcePart>(group.Structs.Length);
        foreach (var structSym in group.Structs)
        {
            var part = StructTranspiler.WriteDefinitionPart(structSym, ref context, isolate: false,
                StructBodyPlacement.Declaration);
            part = part with { Text = forwards.ToString() + part.Text };
            writer.Append(part.Text);
            definitions.Add(part);
        }

        foreach (var part in definitions)
        {
            var bodies = StructTranspiler.WriteDefinitionPart(part.Type, ref context, isolate: false,
                StructBodyPlacement.Definition);
            writer.Append(bodies.Text);
            structSources.Definitions.Add(part with
            {
                DeferredText = bodies.Text,
                Failed = part.Failed || bodies.Failed,
                InternalError = part.InternalError.Length > 0 ? part.InternalError : bodies.InternalError
            });
        }
    }

    /// <summary>
    /// Transpiles the device function of <paramref name="plan"/> into a target dialect forward declaration signature,
    /// along with forward declarations of referenced struct types.
    /// </summary>
    /// <param name="plan">The classified device function.</param>
    /// <param name="reportFailure">An optional callback that receives the constructs that could not be emitted (<see cref="TranspileFailure"/>).</param>
    /// <param name="dialect">The target language dialect to use for code generation.</param>
    /// <returns>
    /// A string containing the forward declaration statements suitable for header inclusion.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="plan"/> is a kernel, which has no forward declaration.</exception>
    internal static string GenerateCudaSignature(in MethodEmissionPlan plan, Action<TranspileFailure>? reportFailure,
        ITranspilerDialect dialect)
    {
        if (plan.Kind == MethodEmissionKind.Kernel)
        {
            throw new ArgumentException("Only a device function has a forward declaration.", nameof(plan));
        }

        if (plan.Kind == MethodEmissionKind.Iterator)
        {
            return "";
        }

        using var session = TranspilationSession.Begin(in plan, reportFailure, dialect);
        if (session.ErrorMessage != null)
        {
            return session.ErrorMessage;
        }

        ref var context = ref session.Context;

        using var mainWriter = new SourceWriter();
        using var sigWriter = new SourceWriter();

        context.Emitter.Writer = sigWriter;

        // A suspending device function always has a symbol
        if (plan.IsSuspendingOn(dialect) && plan.Symbol is { } methodSymbol)
        {
            // The frame is defined with the body; the declaration only needs its name
            var frameName = GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.SuspendingCall.FrameTypePrefix,
                methodSymbol);
            context.Emitter.Writer.AppendLine($"struct {frameName};");
            MethodSignatureTranspiler.WriteSuspendingDeviceSignature(plan.Declaration, methodSymbol, [], ref context);
        }
        else
        {
            MethodSignatureTranspiler.WriteMethodSignature(in plan, hasContext: false, ref context);
        }

        context.Emitter.Writer.AppendLine(";");

        context.Emitter.Writer = mainWriter;
        foreach (var structSym in StructOrdering.GetTopologicallySortedStructs(ref context))
        {
            context.Emitter.Writer.Append("struct ").AppendFullyQualifiedCppName(structSym).AppendLine(";");
        }

        context.Emitter.Writer.Append(sigWriter.ToString());
        return mainWriter.ToString();
    }

    /// <summary>
    /// Transpiles the kernel of <paramref name="plan"/> into a pure C# managed state machine and wrapper for host-side debugging.
    /// </summary>
    /// <returns>A string containing the generated managed C# state machine source code.</returns>
    internal static string GenerateManagedCSharpSource(in MethodEmissionPlan plan) =>
        ManagedCSharpTranspiler.Generate(in plan);

    /// <summary>
    /// Transpiles a device function that may suspend into a managed C# state machine and its frame class, or returns an
    /// empty string for any other device function.
    /// </summary>
    internal static string GenerateManagedDeviceFunctionSource(in MethodEmissionPlan plan) =>
        ManagedCSharpTranspiler.GenerateDeviceFunction(in plan);

    /// <summary>
    /// Transpiles a device function that does not suspend into its managed version (#711): its body rewritten for the
    /// managed path, under a name of its own.
    /// </summary>
    internal static string GenerateManagedVersionSource(in MethodEmissionPlan plan) =>
        ManagedCSharpTranspiler.GenerateManagedVersion(in plan);

    /// <summary>
    /// Transpiles a kernel or suspending device function that reaches only block barriers into its unlowered managed
    /// stack form.
    /// </summary>
    internal static string GenerateManagedStackSource(in MethodEmissionPlan plan) =>
        ManagedCSharpTranspiler.GenerateStackForm(in plan);

    // A kernel context also holds the values the thread published at warp collectives; a device function frame
    // reaches them through the root. Both hold their copied parameters, and the visit counts of the warp collectives
    // of their body.
    private static void WriteContextStruct(string contextName, StateMachineFrame frame,
        in MethodEmissionPlan plan, bool isFrame, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope($"struct {contextName} {{", "};"))
        {
            context.Emitter.Writer.AppendLine($"int {GSharpInternalNames.StateMachine.State} = 0;");
            if (!isFrame)
            {
                WriteThreadStateFields(contextName, in plan, ref context);
            }

            if (frame.WarpSiteCount > 0)
            {
                context.Emitter.Writer.AppendLine(
                    $"uint32_t {GSharpInternalNames.StateMachine.WarpVisits}[{frame.WarpSiteCount}] = {{}};");
            }

            foreach (var parameter in frame.CopiedParameters)
            {
                WriteCopiedParameterMember(parameter, ref context);
            }

            foreach (var slot in frame.Slots)
            {
                if (slot.Kind is FrameSlotKind.Field or FrameSlotKind.SharedMemory or FrameSlotKind.HeldRef)
                {
                    WriteMember(slot.Type, slot.Name, ref context);
                }
            }

            for (var i = 0; i < frame.CallFrameCallees.Length; i++)
            {
                var callee = frame.CallFrameCallees[i];
                context.Emitter.Writer.AppendLine(
                    $"{GlobalCppNames.GetKernelDerivedName(GSharpInternalNames.SuspendingCall.FrameTypePrefix, callee)} {GSharpInternalNames.SuspendingCall.CallFramePrefix}{i};");
            }
        }

        context.Emitter.Writer.AppendLine();
    }

    // The state of the thread that only a kernel context holds: the contexts of the block, the values it published at
    // warp collectives (a kernel that reaches one) and the flags of a grid sync and a block barrier
    private static void WriteThreadStateFields(string contextName, in MethodEmissionPlan plan,
        ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine($"{contextName}* {GSharpInternalNames.StateMachine.AllContexts} = nullptr;");
        if (plan.Symbol is { } kernel &&
            SuspensionAnalysis.ReachesWarpShuffle(kernel, context.Query.SemanticModel.Compilation))
        {
            // Two slots alternate, so the value a slower lane of the group still reads is never overwritten
            context.Emitter.Writer.AppendLine(
                $"{GSharpInternalNames.StateMachine.WarpRecordType} {GSharpInternalNames.StateMachine.WarpRecords}[2] = {{}};");
            context.Emitter.Writer.AppendLine($"uint32_t {GSharpInternalNames.StateMachine.WarpRecordNext} = 0;");
            context.Emitter.Writer.AppendLine($"uint32_t {GSharpInternalNames.StateMachine.WarpRound} = 0;");
            context.Emitter.Writer.AppendLine($"bool {GSharpInternalNames.StateMachine.WarpWaiting} = false;");
            if (SuspensionAnalysis.ReachesActiveMask(kernel, context.Query.SemanticModel.Compilation))
            {
                WriteReconvergenceFields(ref context);
            }
        }

        context.Emitter.Writer.AppendLine($"bool {GSharpInternalNames.StateMachine.YieldedForGridSync} = false;");
        context.Emitter.Writer.AppendLine($"bool {GSharpInternalNames.StateMachine.YieldedForBlockBarrier} = false;");
    }

    // The thread-dependent branches and loops of the methods that reach Warp.ActiveMask() that the thread is inside,
    // innermost last, and whether it waits where one of them ends for the other lanes that entered it (#844). Recursion
    // is rejected (GSH0061), so the nesting is bounded; one deeper than the room here is a run-time error
    private static void WriteReconvergenceFields(ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine(
            $"{GSharpInternalNames.StateMachine.WarpInstanceType} {GSharpInternalNames.StateMachine.WarpRegions}[{WarpRegionCapacity}] = {{}};");
        context.Emitter.Writer.AppendLine($"uint32_t {GSharpInternalNames.StateMachine.WarpRegionDepth} = 0;");
        context.Emitter.Writer.AppendLine($"bool {GSharpInternalNames.StateMachine.WarpReconverging} = false;");
        context.Emitter.Writer.AppendLine($"uint32_t {GSharpInternalNames.StateMachine.WarpReconvergeRound} = 0;");
        context.Emitter.Writer.AppendLine(
            $"const char* {GSharpInternalNames.StateMachine.WarpReconvergeLocation} = nullptr;");
        context.Emitter.Writer.AppendLine($"uint32_t {GSharpInternalNames.StateMachine.WarpDecidedRound} = 0;");
        context.Emitter.Writer.AppendLine($"bool {GSharpInternalNames.StateMachine.WarpMayPass} = false;");
    }

    // The branches a thread can be inside at once (ManagedGpuContext keeps as many)
    private const string WarpRegionCapacity = "16";

    // <parameter type> <name>; typed as the parameter is declared, so that a [GpuReadOnly] array keeps its const
    // elements and the copy on the first entry compiles
    private static void WriteCopiedParameterMember(IParameterSymbol parameter, ref TranspileContext context)
    {
        var name = CppNameResolver.Resolve(parameter, parameter.Name, context.Emitter.Dialect);
        if (!parameter.TryGetDeclaringSyntax<ParameterSyntax>(out var syntax))
        {
            WriteMember(parameter.Type, name.ToString(), ref context);
            return;
        }

        var type = parameter.Type;
        StructOrdering.RegisterUsedStructIfApplicable(type, ref context);
        context.Emitter.Dialect.AppendParameter(ref context, syntax, type, parameter);
        context.Emitter.Writer.Append(' ').AppendCppName(name).AppendLine(";");
    }

    // <type> <name>;
    private static void WriteMember(ITypeSymbol type, string name, ref TranspileContext context)
    {
        StructOrdering.RegisterUsedStructIfApplicable(type, ref context);
        context.Emitter.Dialect.AppendType(ref context, type);
        context.Emitter.Writer.Append(' ').Append(name).AppendLine(";");
    }

    // Transpile builds the frame whenever there is a lowered state machine
    private static InvalidOperationException MissingFrame() =>
        new("A lowered state machine has no frame.");

    private static bool TryWriteOneForm(in MethodEmissionPlan plan, LoweredStateMachine? lowered,
        StateMachineFrame? frame, ImmutableArray<ResumeLocal> resumeLocals, BlockSyntax? activeMaskBody,
        ref TranspileContext context, [NotNullWhen(false)] out string? failureOutput)
    {
        WriteStateMachineHeader(in plan, lowered, frame, ref context);
        try
        {
            WriteMethodBody(in plan, lowered, frame, resumeLocals, activeMaskBody, ref context);
            failureOutput = null;
            return true;
        }
        catch (InsufficientExecutionStackException)
        {
            var location = plan.Declaration.Identifier.GetLocation();
            var methodName = plan.Declaration.Identifier.ValueText;
            var failure = new TranspileFailure(GSharpDiagnostics.MethodTooComplexToCompile, location, [methodName]);
            context.Reporter.Fail(GSharpDiagnostics.MethodTooComplexToCompile, location, methodName);
            failureOutput = Aot.NativeModuleAssembler.FormatTranspileFailures([failure.Format()]);
            return false;
        }
    }

    // activeMaskBody: the stack body that the native stack form writes for a method that reaches Warp.ActiveMask()
    // (StackWarpEmitter.GetActiveMaskBody), in place of the declaration's body
    private static void WriteMethodBody(in MethodEmissionPlan plan, LoweredStateMachine? lowered,
        StateMachineFrame? frame, ImmutableArray<ResumeLocal> resumeLocals, BlockSyntax? activeMaskBody,
        ref TranspileContext context)
    {
        var receiver = ReceiverParameter.Plan(in plan);
        var previousSelf = context.Emitter.StructSelf;
        if (receiver.Type is { } receiverType)
        {
            context.Emitter.StructSelf = new StructSelfReference(receiverType, SelfForm.ReceiverParameter);
        }

        // The body names the iteration mask that its own signature declares (a device function that reaches
        // Warp.ActiveMask() on CUDA); a kernel has none
        var previousMaskInScope = context.Emitter.IterationMaskInScope;
        context.Emitter.IterationMaskInScope = plan.Kind != MethodEmissionKind.Kernel && plan.Symbol is { } symbol &&
                                               IterationMaskEmitter.Takes(symbol, ref context);

        try
        {
            using (context.Emitter.Writer.Scope())
            {
                // __gsharp_launch_epoch = __gsharp_epoch;  (a CUDA kernel, before anything that can fail)
                if (plan.Kind == MethodEmissionKind.Kernel && plan.Symbol != null && context.Emitter.Dialect.IsCuda)
                {
                    context.Emitter.Writer.AppendLine(
                        $"{GSharpInternalNames.Prelude.LaunchEpoch} = {GSharpInternalNames.Launcher.Epoch};");
                }

                DynamicSharedMemoryEmitter.WriteKernelPrologue(in plan, ref context);
                StackWarpEmitter.WriteKernelPrologue(in plan, ref context);

                if (plan.HasAutoResult)
                {
                    context.Emitter.Writer.AppendLine(
                        $"unsigned int {GSharpInternalNames.ReturnValue.GlobalThreadIndex} = (blockIdx.z * gridDim.y * gridDim.x + blockIdx.y * gridDim.x + blockIdx.x)" +
                        " * (blockDim.x * blockDim.y * blockDim.z) +" +
                        " threadIdx.z * blockDim.y * blockDim.x + threadIdx.y * blockDim.x + threadIdx.x;");
                }

                if (lowered != null)
                {
                    WriteStateMachineBody(in plan, lowered, frame ?? throw MissingFrame(), resumeLocals, ref context);
                }
                else if (activeMaskBody != null)
                {
                    context.Visitor.Visit(activeMaskBody);
                }
                else if (IrCppMethodBodies.Create(in plan, context.Emitter.Dialect) is { } irBody)
                {
                    irBody.WriteBody(ref context);
                }
                else if (plan.Declaration.Body != null || plan.Declaration.ExpressionBody != null)
                {
                    var previousIterations = context.Emitter.ActiveMaskIterations;
                    var previousScope = context.Emitter.ActiveMaskScope;
                    var previousNextCounter = context.Emitter.NextIterationCounter;
                    var previousNestedPlans = context.Emitter.NestedIterationPlans;
                    var previousPrefixKeys = context.Emitter.ActiveMaskPrefixKeys;
                    try
                    {
                        // A method of a single expression has no loop of its own; its lambdas are nested bodies that plan
                        // their loops in the scope. Nothing of another method stays set when this one is not planned
                        context.Emitter.ActiveMaskScope = null;
                        context.Emitter.NextIterationCounter = 0;
                        context.Emitter.NestedIterationPlans = null;
                        context.Emitter.ActiveMaskPrefixKeys = ImmutableArray<IterationKey>.Empty;
                        if (context.Emitter.Dialect.IsCuda && plan.Symbol != null)
                        {
                            var scope = new ActiveMaskPlanScope(
                                plan.Declaration,
                                isDeviceFunction: plan.Kind != MethodEmissionKind.Kernel);
                            context.Emitter.ActiveMaskScope = scope;
                            if (plan.Declaration.Body is { } methodBody)
                            {
                                var iterationPlan = ActiveMaskIterationPlanner.Plan(
                                    methodBody,
                                    scope,
                                    context.Query.SemanticModel,
                                    context.Emitter.Dialect,
                                    firstCounter: 0,
                                    isNested: false);
                                context.Emitter.ActiveMaskIterations = iterationPlan;
                                context.Emitter.NextIterationCounter =
                                    iterationPlan.FirstCounter + iterationPlan.CounterCount;
                                ActiveMaskIterationEmitter.EmitDeclarations(iterationPlan, ref context);
                            }
                        }

                        if (plan.Declaration.Body is { } body)
                        {
                            context.Visitor.Visit(body);
                        }
                        else if (plan.Declaration.ExpressionBody is { } expressionBody)
                        {
                            WriteExpressionBody(in plan, expressionBody, ref context);
                        }
                    }
                    finally
                    {
                        context.Emitter.ActiveMaskIterations = previousIterations;
                        context.Emitter.ActiveMaskScope = previousScope;
                        context.Emitter.NextIterationCounter = previousNextCounter;
                        context.Emitter.NestedIterationPlans = previousNestedPlans;
                        context.Emitter.ActiveMaskPrefixKeys = previousPrefixKeys;
                    }
                }
            }
        }
        finally
        {
            context.Emitter.StructSelf = previousSelf;
            context.Emitter.IterationMaskInScope = previousMaskInScope;
        }
    }

    // The lowered body with the macros that name the state and the grid sync flag, after the copied parameters and the
    // storage of the resume locals
    private static void WriteStateMachineBody(in MethodEmissionPlan plan, LoweredStateMachine lowered,
        StateMachineFrame frame, ImmutableArray<ResumeLocal> resumeLocals, ref TranspileContext context)
    {
        var isFrame = context.Emitter.IsSuspendingDeviceFunction;
        // The grid sync flag belongs to the thread, so a device function sets it on the root
        var gridSyncOwner = isFrame ? GSharpInternalNames.SuspendingCall.Root : GSharpInternalNames.StateMachine.Context;
        context.Emitter.Writer.AppendLine(
            $"#define {GSharpInternalNames.StateMachine.State} {GSharpInternalNames.StateMachine.Context}->{GSharpInternalNames.StateMachine.State}");
        context.Emitter.Writer.AppendLine(
            $"#define {GSharpInternalNames.StateMachine.YieldedForGridSync} {gridSyncOwner}->{GSharpInternalNames.StateMachine.YieldedForGridSync}");
        context.Emitter.Writer.AppendLine(
            $"#define {GSharpInternalNames.StateMachine.YieldedForBlockBarrier} {gridSyncOwner}->{GSharpInternalNames.StateMachine.YieldedForBlockBarrier}");

        if (!isFrame)
        {
            // A kernel is the root of its own thread
            context.Emitter.Writer.AppendLine($"auto* {GSharpInternalNames.SuspendingCall.Root} = {GSharpInternalNames.StateMachine.Context};");
        }

        WriteCopiedParameterInitialization(frame.CopiedParameters, ref context);
        ResumeLocalEmitter.WriteDeclarations(frame, resumeLocals, ref context);
        context.Visitor.Visit(lowered.LoweredBody);

        if (isFrame)
        {
            // Every state returns; this only satisfies the compiler
            context.Emitter.Writer.AppendLine("return false;");
        }

        context.Emitter.Writer.AppendLine($"#undef {GSharpInternalNames.StateMachine.State}");
        context.Emitter.Writer.AppendLine($"#undef {GSharpInternalNames.StateMachine.YieldedForGridSync}");
        context.Emitter.Writer.AppendLine($"#undef {GSharpInternalNames.StateMachine.YieldedForBlockBarrier}");
    }

    // => <expression>: returned, or stored into the result buffer of a kernel with a return value
    private static void WriteExpressionBody(in MethodEmissionPlan plan, ArrowExpressionClauseSyntax expressionBody,
        ref TranspileContext context)
    {
        StatementPrelude.Emit(expressionBody.Expression, ref context);
        if (plan.Symbol is { ReturnsVoid: false })
        {
            context.Emitter.Writer.Append(plan.HasAutoResult
                ? $"{GSharpInternalNames.ReturnValue.Buffer}[{GSharpInternalNames.ReturnValue.GlobalThreadIndex}] = "
                : "return ");
        }

        context.Visitor.Visit(expressionBody.Expression);
        context.Emitter.Writer.AppendLine(";");

        if (plan.HasAutoResult)
        {
            context.Emitter.Writer.AppendLine("return;");
        }
    }

    // On the first entry, the parameters the body assigns are copied into the frame; later resumes keep the frame's copy
    private static void WriteCopiedParameterInitialization(ImmutableArray<IParameterSymbol> parameters,
        ref TranspileContext context)
    {
        if (parameters.Length == 0)
        {
            return;
        }

        context.Emitter.Writer.Append("if");
        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Writer.Append($"{GSharpInternalNames.StateMachine.State}==0");
        }

        using (context.Emitter.Writer.Scope())
        {
            foreach (var parameter in parameters)
            {
                var name = CppNameResolver.Resolve(parameter, parameter.Name, context.Emitter.Dialect);
                context.Emitter.Writer.Append($"{GSharpInternalNames.StateMachine.Context}->").AppendCppName(name)
                    .Append($"={GSharpInternalNames.StateMachine.CopiedParameterPrefix}").AppendCppName(name)
                    .AppendLine(";");
            }
        }
    }
}
