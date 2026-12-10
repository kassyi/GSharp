namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Writes the branch of a launcher that runs the kernel's own C# method under <c>KernelExecution.CSharp</c> of the
/// runtime, from its <see cref="CSharpExecutionPlan"/>: the CPU launcher (<see cref="CpuHostLaunchEmitter"/>) and the
/// CUDA launchers (<see cref="CudaHostLaunchEmitter"/>) write it after their argument and launch checks.
/// </summary>
internal static class CSharpExecutionEmitter
{
    private const string GpuExecutionType = "global::Kassyi.GSharp.Runtime.GpuExecution";
    private const string KernelExecutionType = "global::Kassyi.GSharp.Runtime.KernelExecution";
    private const string RunnerType = "global::Kassyi.GSharp.Runtime.Aot.CSharpKernelRunner";
    private const string StackRunnerType = "global::Kassyi.GSharp.Runtime.Aot.ManagedStackRunner";
    private const string ThreadParameter = GSharpInternalNames.Launcher.CSharpThread;
    private const string AutoResult = GSharpInternalNames.ReturnValue.Buffer;
    private const string Result = GSharpInternalNames.Launcher.CSharpResult;
    private const string MemoryMarshalType = "global::System.Runtime.InteropServices.MemoryMarshal";
    private const string LaunchDimensions = "gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ";

    // if (GpuExecution.Current == KernelExecution.CSharp)
    // { <copies>; [try {] <pins> { CSharpKernelRunner.Run(<launch>, <call>); } [} finally { <copies back> }]
    //   return [__gsharp_auto_result]; }
    // or, when the kernel cannot run as C#, no branch but the one call:
    // CSharpKernelRunner.ThrowIfCSharp("<kernel>", "<reason>");
    /// <summary>Writes the C# execution branch of <paramref name="plan"/>.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="plan">The plan of the launcher.</param>
    /// <param name="allocatesResult">
    /// Whether the branch allocates the auto result itself, for a launcher that allocates it later on its device path
    /// (<see cref="AutoResultEmitter.WriteAllocation(SourceWriter, string?)"/>).
    /// </param>
    public static void WriteBranch(SourceWriter writer, in CSharpExecutionPlan plan, bool allocatesResult = false)
    {
        if (plan.CannotRunReason is { } reason)
        {
            var kernel = SymbolDisplay.FormatLiteral(plan.MessageName, quote: true);
            var because = SymbolDisplay.FormatLiteral(reason, quote: true);
            writer.AppendLine($"{RunnerType}.ThrowIfCSharp({kernel}, {because});");
            return;
        }

        writer.AppendLine($"if ({GpuExecutionType}.Current == {KernelExecutionType}.CSharp)");
        using (writer.Scope())
        {
            if (allocatesResult)
            {
                AutoResultEmitter.WriteAllocation(writer, plan.ReturnTypeName);
            }

            WriteBranchBody(writer, plan);
        }
    }

    /// <summary>
    /// Writes the run of <paramref name="plan"/> and the return that ends it: the body of <see cref="WriteBranch"/>,
    /// which the managed fallback of a kernel that names a file-local type writes in the branch of its own (GSH0119).
    /// The plan of a kernel that cannot run as C# has no body (<see cref="WriteBranch"/> throws for it in one call).
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="plan">The plan of the launcher.</param>
    /// <param name="asManagedFallback">
    /// Whether the managed fallback writes it: the runner then words an operation that cannot run one GPU thread at a time
    /// for that path (<c>CSharpKernelRunner.RunAsManagedFallback</c>).
    /// </param>
    public static void WriteBranchBody(SourceWriter writer, in CSharpExecutionPlan plan,
        bool asManagedFallback = false)
    {
        if (plan.CannotRunReason is not null)
        {
            throw new InvalidOperationException(
                $"Kernel '{plan.MessageName}' cannot run as C#, so its plan has no run to write.");
        }

        if (plan.TargetCheck is { } check)
        {
            LaunchLimitEmitter.WriteTargetSharedMemoryCheck(writer, check.MaxBytes, check.Architecture,
                plan.MessageName, check.HintMaxBytes);
        }

        WriteCopies(writer, plan);
        var run = asManagedFallback ? "RunAsManagedFallback" : "Run";
        WritePinnedRun(writer, plan, $"{RunnerType}.{run}({LaunchDimensions}");
        writer.AppendLine(plan.ReturnsValue ? $"return {AutoResult};" : "return;");
    }

    /// <summary>
    /// Writes the argument copies, fixed pins and <c>ManagedStackRunner.Run(...)</c> call of <paramref name="plan"/>;
    /// a kernel that reaches a warp collective or is cooperative passes those flags after the kernel name, so that its
    /// threads meet there.
    /// </summary>
    public static void WriteStackRun(SourceWriter writer, in KernelHostModel kernel, in CSharpExecutionPlan plan,
        string kernelNameLiteral, bool reachesWarpCollective, bool isCooperative, in ArraySharingPlan sharing)
    {
        WriteCopies(writer, plan);
        // The race ranges are an argument of the call, after the two flags, so a launch that has some writes both flags
        var ranges = ManagedRaceRangeEmitter.ForStack(kernel, plan, sharing);
        var call = (reachesWarpCollective, isCooperative) switch
        {
            _ when !ranges.IsEmpty =>
                $"{StackRunnerType}.Run({LaunchDimensions}, sharedMemBytes, {kernelNameLiteral}, " +
                $"{(reachesWarpCollective ? "true" : "false")}, {(isCooperative ? "true" : "false")}, " +
                GSharpInternalNames.RaceAccess.Ranges,
            (_, true) =>
                $"{StackRunnerType}.Run({LaunchDimensions}, sharedMemBytes, {kernelNameLiteral}, " +
                $"{(reachesWarpCollective ? "true" : "false")}, true",
            (true, false) =>
                $"{StackRunnerType}.Run({LaunchDimensions}, sharedMemBytes, {kernelNameLiteral}, true",
            (false, false) =>
                $"{StackRunnerType}.Run({LaunchDimensions}, sharedMemBytes, {kernelNameLiteral}"
        };
        WritePinnedRun(writer, plan, call, ranges);
    }

    // [<return type>[] __gsharp_csharp_result = __gsharp_auto_result;]
    // <type> __gsharp_csharp_arg_<n> = <parameter>;   (value, in)
    // [WHY] The lambda captures only locals of the branch: a captured local of the whole launcher (the auto result)
    // would make C# allocate the closure when the launcher starts, on every path
    private static void WriteCopies(SourceWriter writer, in CSharpExecutionPlan plan)
    {
        writer.AppendLineIf(plan.ReturnsValue, $"{plan.ReturnTypeName}[] {Result} = {AutoResult};");
        foreach (var argument in plan.Arguments)
        {
            if (!IsPinned(argument))
            {
                writer.AppendLine($"{argument.TypeName} {argument.Local} = {argument.Identifier};");
            }
        }
    }

    // fixed (<element>* __gsharp_csharp_pin_<n> = &ArrayPinning.GetPinnableReference(<span>)) ...
    // fixed (<type>* __gsharp_csharp_pin_<n> = &<ref or out parameter>) ... {
    //   <element>* __gsharp_csharp_arg_<n> = <pin>; [int __gsharp_csharp_len_<n> = <span>.Length;] ... <run> }
    // [WHY] A lambda can capture neither a span nor a fixed local; it captures a copy of the pointer, which stays valid
    // while the caller waits in the fixed statement for the run to end. The pinned reference is null only for a span
    // over no array, so a span over an empty array stays one (fixed (T* p = <span>) would make it default)
    // A stack launch also pins the arrays and array fields that the race detector gets ranges of, and declares the ranges
    // where the pointers of its pinned spans and references are known
    private static void WritePinnedRun(SourceWriter writer, in CSharpExecutionPlan plan, string runnerCall,
        in ManagedRaceRanges ranges = default)
    {
        var pins = 0;
        foreach (var argument in plan.Arguments)
        {
            if (IsSpan(argument))
            {
                writer.Append($"fixed ({argument.TypeName}* {argument.Pinned} = ");
                writer.AppendLine($"&{HostTypeNames.ArrayPinning}.GetPinnableReference({argument.Identifier}))");
                pins++;
            }
            else if (IsPinned(argument))
            {
                writer.AppendLine($"fixed ({argument.TypeName}* {argument.Pinned} = &{argument.Identifier})");
                pins++;
            }
        }

        ManagedRaceRangeEmitter.WritePins(writer, ranges);
        pins += ranges.Pins.IsDefault ? 0 : ranges.Pins.Length;

        using (pins > 0 ? writer.Scope() : default)
        {
            foreach (var argument in plan.Arguments)
            {
                if (IsPinned(argument))
                {
                    writer.AppendLine($"{argument.TypeName}* {argument.Local} = {argument.Pinned};");
                    writer.AppendLineIf(IsSpan(argument), $"int {argument.Length} = {argument.Identifier}.Length;");
                }
            }

            if (!ranges.IsEmpty)
            {
                ManagedRaceRangeEmitter.WriteRangesLocal(writer, ranges);
            }

            WriteRun(writer, plan, runnerCall);
        }
    }

    // <runnerCall>, __gsharp_csharp_thread =>
    //     [__gsharp_csharp_result[__gsharp_csharp_thread] = ]<kernel>(<arguments>));
    private static void WriteRun(SourceWriter writer, in CSharpExecutionPlan plan, string runnerCall)
    {
        writer.Append($"{runnerCall}, {ThreadParameter} => ");
        writer.AppendIf(plan.ReturnsValue, $"{Result}[{ThreadParameter}] = ");
        writer.Append(plan.Method);
        using (writer.Parentheses())
        {
            for (var i = 0; i < plan.Arguments.Length; i++)
            {
                writer.AppendIf(i > 0, ", ");
                WriteArgument(writer, plan.Arguments[i]);
            }
        }

        writer.AppendLine(");");
    }

    private static void WriteArgument(SourceWriter writer, in CSharpArgument argument)
    {
        switch (argument.Kind)
        {
            case CSharpArgumentKind.In:
                writer.Append($"in {argument.Local}");
                break;
            case CSharpArgumentKind.Ref:
                writer.Append($"ref *{argument.Local}");
                break;
            case CSharpArgumentKind.InReference:
                writer.Append($"in *{argument.Local}");
                break;
            case CSharpArgumentKind.Out:
                writer.Append($"out *{argument.Local}");
                break;
            // [WHY] Not the pointer constructor of Span, which rejects an element type that holds references; the
            // fixed statement keeps the elements in place while the run uses the span
            case CSharpArgumentKind.Span:
                writer.Append($"{MemoryMarshalType}.CreateSpan(ref *{argument.Local}, {argument.Length})");
                break;
            case CSharpArgumentKind.ReadOnlySpan:
                writer.Append($"{MemoryMarshalType}.CreateReadOnlySpan(ref *{argument.Local}, {argument.Length})");
                break;
            default:
                writer.Append(argument.Local);
                break;
        }
    }

    // [WHY] A ref or out argument is passed through the pinned caller's variable, never a copy: two parameters that
    // receive one variable, or a ref to an element of an array argument, are one memory in C# (#1061)
    private static bool IsPinned(in CSharpArgument argument) =>
        IsSpan(argument) ||
        argument.Kind is CSharpArgumentKind.Ref or CSharpArgumentKind.Out or CSharpArgumentKind.InReference;

    private static bool IsSpan(in CSharpArgument argument) =>
        argument.Kind is CSharpArgumentKind.Span or CSharpArgumentKind.ReadOnlySpan;
}
