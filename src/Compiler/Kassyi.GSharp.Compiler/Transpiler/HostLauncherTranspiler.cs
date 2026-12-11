using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

using Kassyi.GSharp.Compiler.Marshaling;
using static GSharpInternalNames.Kernel;
using static GSharpInternalNames.Launcher;
using static GSharpInternalNames.ReturnValue;
using static GSharpInternalNames.StateMachine;
using static GSharpInternalNames.Prelude;
using static GSharpInternalNames.NativeStack;

/// <summary>
/// Emits CPU / OpenMP multi-threaded execution launchers for host execution.
/// </summary>
/// <remarks>
/// <para>
/// Each block starts by resetting the shared memory arena of the OpenMP thread that runs it with the launch's
/// <c>sharedMemBytes</c> (<c>__gsharp_reset_smem</c>); the kernel and its device functions place their
/// <c>SharedMemory&lt;T&gt;</c> declarations in it, also those that a state machine keeps in its context (#544).
/// </para>
/// <para>
/// A cooperative kernel with a state machine runs the grid in phases instead (#664): every block has its own contexts and
/// arena for the whole launch, each phase runs every block until each of its threads has reached <c>Gpu.SyncGrid</c> or
/// finished (a thread that arrives first waits there for the others), and
/// the implicit barrier of the OpenMP loop over the blocks is the grid barrier. A block or a representative thread that
/// finishes while the others wait is an error, and so is a grid sync in a kernel that is not cooperative: the GPU never
/// completes such a grid sync, or leaves it undefined.
/// </para>
/// <para>
/// A kernel with contexts keeps one array of frames per OpenMP thread for the launch (<c>__gsharp_block_frames</c>,
/// ThreadAndMemory.hpp) and value-initializes it for each block, as a new array would be.
/// </para>
/// <para>
/// A failed C# check ends the step of its thread (<c>__gsharp_step_abort</c>, ErrorChannel.hpp), which the launcher
/// catches around the step: the thread stops there and the other threads of the launch run on, as on the GPU, where the
/// failing thread exits. The launch reports the first failure.
/// </para>
/// </remarks>
internal static class HostLauncherTranspiler
{
    // [WHY] Native CPU stays a single form: parameters are passed via host memory pointers/references with no
    // parameter-space copy divergence, so writes through a ref parameter are immediately visible to an aliased in
    // parameter without needing a separate by-address kernel or dynamic dispatch.
    public static void WriteCpuLauncher(in MethodEmissionPlan plan,
        IReadOnlyList<VariableDeclaratorSyntax>? contextFields, ref TranspileContext context)
    {
        var hasContext = contextFields != null;
        var usesStack = context.Emitter.Dialect.RunsThreadsOnOwnStacks();
        var effectiveHasContext = hasContext || usesStack;
        var method = plan.Declaration;
        var methodSymbol = plan.Symbol;
        if (methodSymbol == null)
        {
            return;
        }

        // The user structs that the launcher takes by pointer and copies into locals of the kernel's parameter names (#511)
        var structArguments = GetStructArguments(methodSymbol);
        WriteLauncherSignature(in plan, methodSymbol, structArguments, ref context);
        var traits = KernelStepTraits.None;
        if (effectiveHasContext)
        {
            traits |= KernelStepTraits.HasContext;
        }

        if (plan.HasAutoResult)
        {
            traits |= KernelStepTraits.HasAutoResult;
        }

        if (usesStack)
        {
            traits |= KernelStepTraits.UsesStack;
        }
        else if (effectiveHasContext && methodSymbol.IsCooperativeKernel())
        {
            traits |= KernelStepTraits.Cooperative;
        }

        // The stack model meets the lanes of a warp in the rounds of the state machine: the same gate before a step,
        // the same check for a stall (StackThreads.hpp)
        if (effectiveHasContext &&
            (usesStack
                ? SuspensionAnalysis.ReachesWarpShuffleOnStack(methodSymbol, context.Query.SemanticModel.Compilation)
                : SuspensionAnalysis.ReachesWarpShuffle(methodSymbol, context.Query.SemanticModel.Compilation)))
        {
            traits |= KernelStepTraits.ReachesWarpShuffle;
        }

        // The places that the report of a block split between Gpu.SyncThreads and Gpu.SyncGrid names (#2421)
        var (blockBarrierPlaces, gridSyncPlaces) = (traits & KernelStepTraits.Cooperative) != 0
            ? BarrierSitePlaces.DescribeKernel(methodSymbol, context.Query.SemanticModel.Compilation)
            : (string.Empty, string.Empty);
        var step = new KernelStep(method, GlobalCppNames.GetKernelName(methodSymbol),
            KernelHostNames.GetMessageName(methodSymbol), traits, blockBarrierPlaces, gridSyncPlaces);
        WriteLauncherBody(GlobalCppNames.GetKernelDerivedName(ContextPrefix, methodSymbol), step, structArguments,
            ref context);
    }

    // extern "C" __declspec(dllexport) void <launch export>(<launch dimensions>, <sharedMemBytes>, <blocks>,
    //     <kernel parameters>[, <result>* __restrict__ __gsharp_auto_result])
    private static void WriteLauncherSignature(in MethodEmissionPlan plan, IMethodSymbol methodSymbol,
        ITypeSymbol?[] structArguments, ref TranspileContext context)
    {
        var method = plan.Declaration;
        context.Emitter.Writer.AppendLine();
        context.Emitter.Writer.Append("extern \"C\" __declspec(dllexport) void");
        context.Emitter.Writer.Append(' ')
            .Append(GlobalCppNames.GetKernelDerivedName(LaunchExportPrefix, methodSymbol))
            .Append('(');

        // Launch dimensions, and the number of blocks that the managed wrapper counted in 64 bits
        // (LaunchLimits.CheckLaunch): the CPU paths run every grid that the GPU runs, where a 32-bit product of the
        // dimensions wraps (#805)
        context.Emitter.Writer.Append(
            $"uint32_t {GridDimX}, uint32_t {GridDimY}, uint32_t {GridDimZ}, ");
        context.Emitter.Writer.Append(
            $"uint32_t {BlockDimX}, uint32_t {BlockDimY}, uint32_t {BlockDimZ}, uint32_t {SharedMemBytes}, ");
        context.Emitter.Writer.Append($"int64_t {TotalBlocks}");

        WriteLauncherParameters(structArguments, method.ParameterList.Parameters, ref context);

        if (plan.HasAutoResult)
        {
            context.Emitter.Writer.Append(", ");
            context.Emitter.Dialect.AppendType(ref context, methodSymbol.ReturnType);
            context.Emitter.Writer.Append($"* __restrict__ {Buffer}");
        }

        context.Emitter.Writer.AppendLine(")");
    }

    // { <struct argument copies> <error slot> <the grid: cooperative phases or independent blocks> <report the error to the host> }
    private static void WriteLauncherBody(string contextName, in KernelStep step, ITypeSymbol?[] structArguments,
        ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            WriteStructArgumentCopies(structArguments, step.Method.ParameterList.Parameters, ref context);
            context.Emitter.Writer.AppendLine($"{HostLastError}.Reset();");
            context.Emitter.Writer.AppendLine($"GSharpErrorSlot {Error};");
            if (step.IsCooperative)
            {
                CooperativeLauncherTranspiler.WriteCooperativeGrid(contextName, step, ref context);
            }
            else
            {
                WriteIndependentBlocks(contextName, step, ref context);
            }

            context.Emitter.Writer.AppendLine($"if ({Error}.HasError()) {{");
            context.Emitter.Writer.AppendLine(
                $"{HostLastError}.Report(static_cast<GSharpErrorCode>({Error}.code.load(std::memory_order_acquire)), {Error}.message);");
            context.Emitter.Writer.AppendLine("}");
        }
    }

    // Every block runs to its end on the OpenMP thread that takes it, with the thread's arena. A kernel with contexts
    // keeps one array of frames per OpenMP thread for the launch and initializes it again for each block
    private static void WriteIndependentBlocks(string contextName, in KernelStep step, ref TranspileContext context)
    {
        if (step.UsesStack)
        {
            StackLauncherTranspiler.WriteIndependentBlocks(step, ref context);
            return;
        }

        if (!step.HasContext)
        {
            context.Emitter.Writer.AppendLine("#pragma omp parallel for schedule(dynamic)");
            WriteBlockIterations(step, ref context);
            return;
        }

        // #pragma omp parallel { __gsharp_block_frames<<context>> __gsharp_contexts; #pragma omp for schedule(dynamic)
        // <blocks> }
        context.Emitter.Writer.AppendLine("#pragma omp parallel");
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendLine($"{BlockFrames}<{contextName}> {Contexts};");
            context.Emitter.Writer.AppendLine("#pragma omp for schedule(dynamic)");
            WriteBlockIterations(step, ref context);
        }
    }

    // for (<block>) {
    //     try { <coordinates> <arena> <block state> [<frames of the block> <rounds> | <threads>] } <catches>
    // }
    private static void WriteBlockIterations(in KernelStep step, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine(
            $"for (int64_t {BlockLoopIndex} = 0; {BlockLoopIndex} < {TotalBlocks}; {BlockLoopIndex}++)");
        using (context.Emitter.Writer.Scope())
        {
            // The whole block runs in a try inside the iteration: memory that cannot be allocated (also the contexts of
            // a large block) or a stall of its warps ends the block there and never leaves the OpenMP loop
            context.Emitter.Writer.AppendLine("try");
            using (context.Emitter.Writer.Scope())
            {
                WriteBlockCoordinates(ref context);
                context.Emitter.Writer.AppendLine($"{ResetSharedMemory}({SharedMemBytes});");
                WriteBlockState(ref context);
                if (step.HasContext)
                {
                    context.Emitter.Writer.AppendLine(
                        $"{Contexts}.reset({BlockDimX} * {BlockDimY} * {BlockDimZ});");

                    context.Emitter.Writer.AppendLine($"for (auto& {ContextItem} : {Contexts}) {{");
                    context.Emitter.Writer.AppendLine($"{ContextItem}.{State} = 0;");
                    context.Emitter.Writer.AppendLine($"{ContextItem}.{AllContexts} = {Contexts}.data();");

                    context.Emitter.Writer.AppendLine("}");
                    context.Emitter.Writer.AppendLine($"bool {AnyActive} = true;");
                    WriteRoundDeclaration(step, ref context);
                    context.Emitter.Writer.AppendLine($"while ({AnyActive})");
                    using (context.Emitter.Writer.Scope())
                    {
                        context.Emitter.Writer.AppendLine($"{AnyActive} = false;");
                        WriteBlockLoop(step, declaresThreadsPerBlock: true, ref context);
                    }
                }
                else
                {
                    WriteBlockLoop(step, declaresThreadsPerBlock: true, ref context);
                }
            }

            WriteStepAbortCatches(ref context);
        }
    }

    /// <summary>
    /// The struct type of each parameter that the CPU launcher takes as a pointer to the host value
    /// (<see cref="KernelParameterShape.IsCpuValueStruct"/>, the classification of the delegate that calls the
    /// launcher, and a <c>Nullable</c> of an array-like value such as <c>Memory&lt;T&gt;?</c>), by parameter index;
    /// <see langword="null"/> for the other parameters.
    /// </summary>
    internal static ITypeSymbol?[] GetStructArguments(IMethodSymbol kernel)
    {
        var structArguments = new ITypeSymbol?[kernel.Parameters.Length];
        for (var i = 0; i < structArguments.Length; i++)
        {
            var parameter = kernel.Parameters[i];
            // A Nullable<array-like> (Memory<T>?) is a generic struct, which the runtime marshaller cannot pass by
            // value
            var shape = KernelParameterShape.Classify(parameter);
            // ... except a ref / out one that the kernel may assign, which the kernel takes by its address
            if (shape.IsCpuValueStruct || shape is { IsArray: true, IsNullableValue: true, IsArrayReference: false })
            {
                structArguments[i] = shape.IsCpuValueStruct
                    ? parameter.Type.UnwrapNullableArrayLike() ?? parameter.Type
                    : parameter.Type;
            }
        }

        return structArguments;
    }

    // , <parameter>, ... with a user struct by value as const <S>* __gsharp_arg_<n>: the delegate passes the address of
    // the host value instead of the value, so that the runtime marshaller does not convert it (#511)
    private static void WriteLauncherParameters(ITypeSymbol?[] structArguments,
        SeparatedSyntaxList<ParameterSyntax> parameters, ref TranspileContext context)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (parameter.Type is null)
            {
                continue;
            }

            context.Emitter.Writer.Append(", ");
            if (i < structArguments.Length && structArguments[i] is { } structType)
            {
                StructOrdering.RegisterUsedStructIfApplicable(structType, ref context);
                context.Emitter.Writer.Append("const ");
                context.Emitter.Dialect.AppendType(ref context, structType);
                context.Emitter.Writer.Append($"* {StructArgumentPrefix}{i}");
            }
            else
            {
                MethodSignatureTranspiler.WriteParameter(parameter, false, ref context);
            }
        }
    }

    // <S> <parameter> = *__gsharp_arg_<n>; for each user struct by value, so that the kernel calls pass it by value as
    // before
    private static void WriteStructArgumentCopies(ITypeSymbol?[] structArguments,
        SeparatedSyntaxList<ParameterSyntax> parameters, ref TranspileContext context)
    {
        for (var i = 0; i < parameters.Count && i < structArguments.Length; i++)
        {
            if (structArguments[i] is not { } structType)
            {
                continue;
            }

            var parameter = parameters[i];
            context.Emitter.Dialect.AppendType(ref context, structType);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendDeclaredName(parameter, parameter.Identifier, ref context);
            context.Emitter.Writer.AppendLine($" = *{StructArgumentPrefix}{i};");
        }
    }

    // <context>* __gsharp_contexts = __gsharp_grid_contexts.data() + (size_t)<block> * __gsharp_threads_per_block;
    internal static void WriteBlockContexts(string contextName, ref TranspileContext context) =>
        context.Emitter.Writer.AppendLine(
            $"{contextName}* {Contexts} = {GridContexts}.data() + (size_t){BlockLoopIndex} * {ThreadsPerBlock};");

    internal static void WriteBlockCoordinates(ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine($"int32_t {BlockX} = (int32_t)({BlockLoopIndex} % {GridDimX});");
        context.Emitter.Writer.AppendLine(
            $"int32_t {BlockY} = (int32_t)(({BlockLoopIndex} / {GridDimX}) % {GridDimY});");
        context.Emitter.Writer.AppendLine(
            $"int32_t {BlockZ} = (int32_t)({BlockLoopIndex} / ((int64_t){GridDimX} * {GridDimY}));");
    }

    // __gsharp_set_block_idx(<block>, <block dimensions>, <grid dimensions>); __gsharp_active_error_slot = &<error>;
    // [WHY] Once per block, before its threads run: nothing a thread runs writes these thread-locals, so a resume
    // sets only threadIdx. The native build runs without /Og (#1078), so a write that is repeated is not removed.
    internal static void WriteBlockState(ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine(
            $"{SetBlockIndex}({BlockX}, {BlockY}, {BlockZ}, {BlockDimX}, {BlockDimY}, {BlockDimZ}, " +
            $"{GridDimX}, {GridDimY}, {GridDimZ});");
        context.Emitter.Writer.AppendLine($"{ActiveErrorSlot} = &{Error};");
    }

    // [<threads> counter;] for (<z>) { for (<y>) { for (<x>) { [<context> = contexts[<thread>];] <the thread runs>
    // [<thread>++;] } } }
    // The threads run in the order of the linear index (x fastest) without a division: <thread> counts it up.
    internal static void WriteBlockLoop(in KernelStep step, bool declaresThreadsPerBlock, ref TranspileContext context)
    {
        // Only the barrier release and the warp helpers read the count: the thread loops count the dimensions
        if (declaresThreadsPerBlock && (step.HasContext || step.ReachesWarpShuffle))
        {
            context.Emitter.Writer.AppendLine(
                $"int32_t {ThreadsPerBlock} = (int32_t)({BlockDimX} * {BlockDimY} * {BlockDimZ});");
        }

        if (step.ReachesWarpShuffle)
        {
            context.Emitter.Writer.AppendLine($"{Round}++;");
            context.Emitter.Writer.AppendLine($"bool {Stepped} = false;");
        }

        // [WHY] The threads of a block run one after another on the OpenMP thread that runs the block: the shared memory
        // arena and the warp exchange of the block belong to that thread, so a nested parallel loop must not spread them
        if (step.HasContext)
        {
            context.Emitter.Writer.AppendLine($"uint32_t {ContextThreadIndex} = 0;");
        }

        var counts = step.HasContext ? $", {ContextThreadIndex}++" : "";
        context.Emitter.Writer.AppendLine(
            $"for (int32_t {ThreadZ} = 0; {ThreadZ} < (int32_t){BlockDimZ}; {ThreadZ}++)");
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendLine(
                $"for (int32_t {ThreadY} = 0; {ThreadY} < (int32_t){BlockDimY}; {ThreadY}++)");
            using (context.Emitter.Writer.Scope())
            {
                context.Emitter.Writer.AppendLine(
                    $"for (int32_t {ThreadX} = 0; {ThreadX} < (int32_t){BlockDimX}; {ThreadX}++{counts})");
                using (context.Emitter.Writer.Scope())
                {
                    WriteThreadTurn(step, ref context);
                }
            }
        }

        if (step.ReachesWarpShuffle)
        {
            WriteWarpStallCheck(ref context);
        }

        if (step.HasContext)
        {
            WriteBlockBarrierRelease(step, ref context);
        }
    }

    // [auto& <context> = __gsharp_contexts[<thread>]; if (<runnable>) { <the thread runs>; if (<runnable>) {
    // __gsharp_any_active = true; } }]: one turn of one thread in the loop of its block
    private static void WriteThreadTurn(in KernelStep step, ref TranspileContext context)
    {
        if (step.HasContext)
        {
            // The context of the thread is taken once: the same reference serves every use below
            context.Emitter.Writer.AppendLine($"auto& {ThreadContextRef} = {Contexts}[{ContextThreadIndex}];");
            // A thread that waits at a block barrier or at the grid sync does not run
            context.Emitter.Writer.AppendLine($"if ({RunnableCondition})");
        }

        using (step.HasContext ? context.Emitter.Writer.Scope() : default)
        {
            WriteSteppedThread(step, ref context);

            if (step.HasContext)
            {
                // The next round runs while a thread can go on: one that stopped at a shuffle runs again, one at a
                // barrier waits
                context.Emitter.Writer.AppendLine($"if ({RunnableCondition})");
                using (context.Emitter.Writer.Scope())
                {
                    context.Emitter.Writer.AppendLine($"{AnyActive} = true;");
                }
            }
        }
    }

    // uint32_t __gsharp_round = 0; in a kernel that reaches a warp collective: the launcher's rounds of the block, which
    // tell when a lane published (#1468)
    internal static void WriteRoundDeclaration(in KernelStep step, ref TranspileContext context)
    {
        if (step.ReachesWarpShuffle)
        {
            context.Emitter.Writer.AppendLine($"uint32_t {Round} = 0;");
        }
    }

    // [WHY] A thread that waits at a warp collective counts as one that can go on, so a round in which none of them ran
    // means that they wait for lanes that never reach the same call: the GPU leaves that undefined (#1468), and the next
    // round would be the same.
    // if (__gsharp_any_active && !__gsharp_stepped) { __gsharp_warp_report_stall(<contexts>, <threads>); }
    private static void WriteWarpStallCheck(ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine($"if ({AnyActive} && !{Stepped})");
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendLine(
                $"{WarpReportStall}(&{Contexts}[0], (uint32_t){ThreadsPerBlock});");
        }
    }

    // __gsharp_set_thread_only_idx(<thread>); the block and grid values were set once by WriteBlockState
    private const string SetThreadIndexCall = $"{SetThreadOnlyIndex}({ThreadX}, {ThreadY}, {ThreadZ});";

    // The context of the thread being stepped: the reference that WriteBlockLoop took once
    private const string ThreadContext = ThreadContextRef;

    // <thread>.__gsharp_state != -1 && !<thread>.__gsharp_yielded_for_block_barrier && !<thread>.__gsharp_yielded_for_grid_sync
    private const string RunnableCondition =
        $"{ThreadContext}.{State} != -1 && !{ThreadContext}.{YieldedForBlockBarrier} && " +
        $"!{ThreadContext}.{YieldedForGridSync}";

    private static void WriteSteppedThread(in KernelStep step, ref TranspileContext context)
    {
        // A thread that waits at a warp collective runs once the lanes of its mask have met there (#1468)
        if (step.ReachesWarpShuffle)
        {
            context.Emitter.Writer.AppendLine(
                $"if ({WarpCanRun}(&{Contexts}[0], {ContextThreadIndex}, (uint32_t){ThreadsPerBlock}, {Round}))");
        }

        using (step.ReachesWarpShuffle ? context.Emitter.Writer.Scope() : default)
        {
            context.Emitter.Writer.AppendLineIf(step.ReachesWarpShuffle, $"{Stepped} = true;");
            context.Emitter.Writer.AppendLine("try");
            using (context.Emitter.Writer.Scope())
            {
                context.Emitter.Writer.AppendLine(SetThreadIndexCall);
                WriteKernelCall(step, ref context);
                if (step.HasContext && !step.UsesStack)
                {
                    WriteGridSyncCheck(step, ref context);
                }
            }

            WriteThreadFailureCatch(step, ref context);
        }
    }

    // [WHY] A failed check ends the step of its thread with __gsharp_step_abort after recording the failure: the thread
    // stops there, as the thread of the GPU exits, and the other threads of the launch run on. A thread with a context
    // has finished and waits nowhere, so the block barrier and the warp collectives no longer count it (an exited lane
    // on the GPU). catch (const __gsharp_step_abort&) { [<context>.__gsharp_state = -1; <its waits> = false;] }
    private static void WriteThreadFailureCatch(in KernelStep step, ref TranspileContext context)
    {
        if (!step.HasContext)
        {
            context.Emitter.Writer.AppendLine($"catch (const {StepAbort}&) {{}}");
            return;
        }

        context.Emitter.Writer.AppendLine($"catch (const {StepAbort}&)");
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendLine($"{ThreadContext}.{State} = -1;");
            context.Emitter.Writer.AppendLine($"{ThreadContext}.{YieldedForBlockBarrier} = false;");
            context.Emitter.Writer.AppendLine($"{ThreadContext}.{YieldedForGridSync} = false;");
        }
    }

    // [WHY] A thread that stopped at Gpu.SyncThreads waits there until no thread of the block can run any more, that is,
    // until every thread that has not finished waits at a barrier: only then does the block barrier let them all pass,
    // as on the GPU. A thread that stopped at a shuffle can run, so a warp that is still in a shuffle reaches the barrier
    // first (#664 review).
    // In a cooperative kernel, a block whose threads wait at Gpu.SyncThreads and at Gpu.SyncGrid at once is not released:
    // it is marked, and the launcher reports it after the phase (#2421).
    // if (!__gsharp_any_active) { if (<some wait at the block barrier and others at the grid sync>) {
    // __gsharp_barrier_split = true; } else { for (<thread>) { if (<thread waits at the block barrier>) { <release it>;
    // __gsharp_any_active = true; } } } }
    private static void WriteBlockBarrierRelease(in KernelStep step, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine($"if (!{AnyActive})");
        using (context.Emitter.Writer.Scope())
        {
            if (!step.IsCooperative)
            {
                WriteBarrierReleaseLoop(ref context);
                return;
            }

            context.Emitter.Writer.AppendLine(
                $"if ({BlockBarrierMeetsGridSync}({Contexts}, {ThreadsPerBlock}))");
            using (context.Emitter.Writer.Scope())
            {
                context.Emitter.Writer.AppendLine($"{BarrierSplit} = true;");
            }

            context.Emitter.Writer.AppendLine("else");
            using (context.Emitter.Writer.Scope())
            {
                WriteBarrierReleaseLoop(ref context);
            }
        }
    }

    // for (<thread>) { if (<thread waits at the block barrier>) { <release it>; __gsharp_any_active = true; } }
    private static void WriteBarrierReleaseLoop(ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine(
            $"for (int32_t {ThreadLoopIndex} = 0; {ThreadLoopIndex} < {ThreadsPerBlock}; {ThreadLoopIndex}++)");
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendLine($"if ({Contexts}[{ThreadLoopIndex}].{YieldedForBlockBarrier})");
            using (context.Emitter.Writer.Scope())
            {
                context.Emitter.Writer.AppendLine($"{Contexts}[{ThreadLoopIndex}].{YieldedForBlockBarrier} = false;");
                context.Emitter.Writer.AppendLine($"{AnyActive} = true;");
            }
        }
    }

    // <kernel>(<arguments>[, &<context of the thread>][, __gsharp_auto_result]);
    // or __gsharp_stack_resume(<thread>);
    private static void WriteKernelCall(in KernelStep step, ref TranspileContext context)
    {
        if (step.UsesStack)
        {
            context.Emitter.Writer.AppendLine($"{Resume}({ThreadContext});");
            return;
        }

        WriteDirectKernelCall(step, step.HasContext, ref context);
        context.Emitter.Writer.AppendLine(";");
    }

    // <kernel>(<arguments>[, &<context of the thread>][, __gsharp_auto_result])
    internal static void WriteDirectKernelCall(in KernelStep step, bool includeContext, ref TranspileContext context)
    {
        context.Emitter.Writer.Append(step.MethodName);
        using (context.Emitter.Writer.Parentheses())
        {
            var isFirst = true;

            foreach (var parameter in step.Method.ParameterList.Parameters)
            {
                AppendArgumentSeparator(ref isFirst, ref context);
                CppNameResolver.AppendDeclaredName(parameter, parameter.Identifier, ref context);
            }

            if (includeContext)
            {
                AppendArgumentSeparator(ref isFirst, ref context);
                context.Emitter.Writer.Append($"&{ThreadContextRef}");
            }

            if (step.HasAutoResult)
            {
                AppendArgumentSeparator(ref isFirst, ref context);
                context.Emitter.Writer.Append(Buffer);
            }
        }
    }

    // The thread stopped at Gpu.SyncGrid: in a cooperative kernel it waits there until the next phase, which clears the
    // flag; any other kernel fails.
    // if (<context of the thread>.__gsharp_yielded_for_grid_sync) { __gsharp_grid_sync_reached = true; | __gsharp_trap(...); }
    private static void WriteGridSyncCheck(in KernelStep step, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine($"if ({ThreadContext}.{YieldedForGridSync})");
        using (context.Emitter.Writer.Scope())
        {
            if (step.IsCooperative)
            {
                context.Emitter.Writer.AppendLine($"{GridSyncReached} = true;");
            }
            else
            {
                context.Emitter.Writer.Append($"{Trap}(GSharpErrorCode::InvalidOperation, ");
                CppStringLiteral.Append(
                    context.Emitter.Writer,
                    $"G#: Gpu.SyncGrid reached in {step.MessageName}, which is not [GpuKernel(Cooperative = true)]");
                context.Emitter.Writer.AppendLine(");");
            }
        }
    }

    // A failure of the launcher itself (a stall of the warps of the block) or memory that cannot be allocated ends the
    // block with an exception, which stops at the try of the block, inside the iteration of the OpenMP loop: catch
    // (const __gsharp_step_abort&) {} catch (const std::bad_alloc&) { <report> }
    internal static void WriteStepAbortCatches(ref TranspileContext context)
    {
        // The failure was reported before the throw
        context.Emitter.Writer.AppendLine($"catch (const {StepAbort}&) {{}}");
        context.Emitter.Writer.AppendLine("catch (const std::bad_alloc&)");
        using (context.Emitter.Writer.Scope())
        {
            WriteAllocationFailure(ref context);
        }
    }

    // [WHY] Reported into the slot of the launch itself: memory can run out before a thread of this launch has set the
    // active slot of the OpenMP thread, which may still point at the slot of an earlier launch
    internal static void WriteAllocationFailure(ref TranspileContext context) =>
        context.Emitter.Writer.AppendLine(
            $"{Error}.Report(GSharpErrorCode::InvalidOperation, \"G#: the native CPU path could not allocate memory for a kernel step\");");

    private static void AppendArgumentSeparator(ref bool isFirst, ref TranspileContext context)
    {
        if (!isFirst)
        {
            context.Emitter.Writer.Append(", ");
        }

        isFirst = false;
    }

    // What the launcher calls for each thread: the kernel, how it is called and how its grid syncs are handled
    internal readonly struct KernelStep(
        MethodDeclarationSyntax method,
        string methodName,
        string messageName,
        KernelStepTraits traits,
        string blockBarrierPlaces,
        string gridSyncPlaces)
    {
        public MethodDeclarationSyntax Method { get; } = method;

        public string MethodName { get; } = methodName;

        public string MessageName { get; } = messageName;

        // How the report of a block split between Gpu.SyncThreads and Gpu.SyncGrid names the places of the two calls
        // that the kernel reaches (BarrierSitePlaces.Describe); empty unless the kernel is cooperative
        public string BlockBarrierPlaces { get; } = blockBarrierPlaces;

        public string GridSyncPlaces { get; } = gridSyncPlaces;

        public bool HasContext => (traits & KernelStepTraits.HasContext) != 0;

        public bool HasAutoResult => (traits & KernelStepTraits.HasAutoResult) != 0;

        // A cooperative kernel with a state machine: it runs in grid phases
        public bool IsCooperative => (traits & KernelStepTraits.Cooperative) != 0;

        public bool ReachesWarpShuffle => (traits & KernelStepTraits.ReachesWarpShuffle) != 0;

        public bool UsesStack => (traits & KernelStepTraits.UsesStack) != 0;
    }
}
