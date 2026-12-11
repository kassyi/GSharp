using Kassyi.GSharp.Compiler.Targets;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Emits the CPU <c>Launch{Kernel}Ptr</c> launcher, which has the signature of the CUDA one
/// (<see cref="WrapperEmitter.WriteLaunchMethodSignature"/>) and calls the native launcher export through an unmanaged
/// function pointer, from <see cref="CpuPointerLaunchPlan"/>.
/// </summary>
internal static class CpuPointerLaunchEmitter
{
    private const string FunctionHandle = GSharpInternalNames.Launcher.FunctionHandle;
    private const string ModulePath = CpuHostLaunchEmitter.ModulePathExpression;
    private const string CpuKernelLoader = HostTypeNames.CpuKernelLoader;

    // <checks of the proxies>; <launch check>; <auto result>; <C# execution: ThrowIfCSharp>;
    // CpuKernelLoader.ThrowIfManagedForPointer(<dll path>, <pointer launcher>, <launcher>);
    // <function pointer> __gsharp_hfunc =
    //     (<function pointer>)CpuKernelLoader.LoadAotKernelPtr(<export>, <dll path>[, <error sites>]);
    // [fixed (<result>* p = <auto result>)] { <nullable proxies>; __gsharp_hfunc(...); <error check> }
    /// <summary>Emits the CPU pointer launcher of <paramref name="kernel"/>.</summary>
    public static void Write(SourceWriter writer, in KernelEmission kernel, Accessibility accessibility,
        in TargetLimits targetLimits)
    {
        var plan = CpuPointerLaunchPlan.Create(kernel.Host);
        using var suppression = writer.WarningSuppressed(ManagedPointerWarning.Id);
        WrapperEmitter.WriteLaunchMethodSignature(writer, kernel, isDevicePtr: true, accessibility);
        using (writer.Scope())
        {
            WrapperEmitter.WritePointerArrayArgumentChecks(writer, kernel.Host);
            LaunchLimitEmitter.WriteCpuCheck(writer, kernel.Host, targetLimits);
            AutoResultEmitter.WriteAllocation(writer, kernel.Host);
            CSharpExecutionEmitter.WriteBranch(writer, CSharpExecutionPlan.Create(kernel.Host, isDevicePtr: true));
            WriteManagedExecutionCheck(writer, plan);
            WriteFunctionPointer(writer, kernel, plan.Arguments);
            // [WHY] No alias groups (LaunchAliasPlan): the native kernel reads and writes the caller's memory through
            // the caller's addresses, with no copy or shadow of its own, so overlapping arguments already overlap there
            WriteResultAndCall(writer, kernel.Host, plan.Arguments);
        }
    }

    // CpuKernelLoader.ThrowIfManagedForPointer(__gsharp_module.NativeLibraryPath, "<pointer launcher>", "<launcher>");
    private static void WriteManagedExecutionCheck(SourceWriter writer, in CpuPointerLaunchPlan plan)
    {
        var pointerLauncher = SymbolDisplay.FormatLiteral(plan.PointerLauncherName, quote: true);
        var launcher = SymbolDisplay.FormatLiteral(plan.LauncherName, quote: true);
        writer.AppendLine(
            $"{CpuKernelLoader}.ThrowIfManagedForPointer({ModulePath}, {pointerLauncher}, {launcher});");
    }

    // <function pointer> __gsharp_hfunc =
    //     (<function pointer>)CpuKernelLoader.LoadAotKernelPtr("<export>", <dll path>[, <error sites>]);
    // [WHY] The type is written out rather than var: a user type named var would take the declaration
    private static void WriteFunctionPointer(SourceWriter writer, in KernelEmission kernel,
        in CpuNativeArgumentPlan arguments)
    {
        WriteFunctionPointerType(writer, arguments);
        writer.Append($" {FunctionHandle} = ");
        using (writer.Parentheses())
        {
            WriteFunctionPointerType(writer, arguments);
        }

        writer.Append($"{CpuKernelLoader}.LoadAotKernelPtr");
        CpuHostLaunchEmitter.WriteLoadArguments(writer, kernel);
    }

    // delegate* unmanaged[Cdecl]<<launch dimensions>, <arguments>[, <result>], void>
    private static void WriteFunctionPointerType(SourceWriter writer, in CpuNativeArgumentPlan arguments)
    {
        writer.Append("delegate* unmanaged[Cdecl]<uint, uint, uint, uint, uint, uint, uint, long, ");
        foreach (var argument in arguments.Arguments)
        {
            writer.Append($"{argument.TypeName}, ");
        }

        writer.AppendIf(arguments.ResultTypeName is not null, $"{arguments.ResultTypeName}, ");
        writer.Append("void>");
    }

    // A converted returned struct: <declarations>; try { <shadow>; <call>; <conversion> } finally { <release> }
    private static void WriteResultAndCall(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments)
    {
        if (!AutoResultEmitter.TryWriteCpuConvertedDeclaration(writer, kernel))
        {
            WritePinnedCall(writer, kernel, arguments);
            AutoResultEmitter.WriteReturn(writer, kernel);
            return;
        }

        writer.AppendLine("try");
        using (writer.Scope())
        {
            AutoResultEmitter.WriteCpuConvertedMarshal(writer, kernel);
            WritePinnedCall(writer, kernel, arguments);
            AutoResultEmitter.WriteCpuConvertedUnmarshal(writer, kernel);
        }

        writer.AppendLine("finally");
        using (writer.Scope())
        {
            AutoResultEmitter.WriteCpuConvertedRelease(writer, kernel);
        }

        AutoResultEmitter.WriteReturn(writer, kernel);
    }

    // [fixed (<result>* p___gsharp_auto_result = <auto result or its shadow>)] { <nullable proxies>; <call> }
    // [WHY] Only the auto result is a managed array; every other argument is the caller's address or value
    private static void WritePinnedCall(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments)
    {
        if (!AutoResultEmitter.TryWriteCpuFixed(writer, kernel))
        {
            CpuNativeCallEmitter.WriteNullableProxies(writer, kernel, arguments, copyCallerProxy: true);
            ArrayReferenceWriteBack.WriteCpuSlots(writer, kernel, arguments, copyCallerProxy: true);
            CpuNativeCallEmitter.WriteCall(writer, kernel, arguments, ArrayReferenceWriteBack.HasSlots(kernel));
            ArrayReferenceWriteBack.WriteCpuAssignments(writer, kernel, arguments, isPointerLauncher: true);
            return;
        }

        using (writer.Scope())
        {
            CpuNativeCallEmitter.WriteNullableProxies(writer, kernel, arguments, copyCallerProxy: true);
            ArrayReferenceWriteBack.WriteCpuSlots(writer, kernel, arguments, copyCallerProxy: true);
            CpuNativeCallEmitter.WriteCall(writer, kernel, arguments, ArrayReferenceWriteBack.HasSlots(kernel));
            ArrayReferenceWriteBack.WriteCpuAssignments(writer, kernel, arguments, isPointerLauncher: true);
        }
    }
}
