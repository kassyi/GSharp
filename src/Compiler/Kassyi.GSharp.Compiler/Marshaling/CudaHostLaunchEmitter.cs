using Kassyi.GSharp.Compiler.Models;
using Kassyi.GSharp.Compiler.Targets;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>Emits the CUDA host launch members of a kernel wrapper class and the per-assembly module context.</summary>
internal static class CudaHostLaunchEmitter
{

    /// <summary>Whether a kernel of <paramref name="kernels"/> gets a launcher (<see cref="WrapperEmitter.GetsLauncher"/>).</summary>
    public static bool HasFunctionFields(EquatableArray<KernelEmission> kernels)
    {
        foreach (var kernel in kernels)
        {
            if (WrapperEmitter.GetsLauncher(kernel))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Emits the leaf class that holds the function fields of the kernels of <paramref name="kernels"/> that get a
    /// launcher (<see cref="HasFunctionFields"/>), inside the root class (<see cref="KernelHostNames.OpenRoot"/>).
    /// </summary>
    // [WHY] A class of its own, not fields of the user's class: C# runs the static field initializers of a partial type
    // in syntax tree order and the generated tree comes after the user's, so a static initializer of the user's that
    // calls a launcher would read a null field. A nested class without a static constructor is initialized when its
    // field is first read (ECMA-335 II.10.5.3.2, beforefieldinit), by initializers that name nothing of the outer
    // class. It is partial so that a second generated part of the class cannot declare it twice.
    // internal static partial class __gsharp_functions { internal static readonly CudaKernelFunction <field> = ...; }
    public static void WriteFunctionHolder(SourceWriter writer, EquatableArray<KernelEmission> kernels,
        string moduleName)
    {
        writer.AppendLine($"internal static partial class {KernelHostNames.FunctionsClassName}");
        using (writer.Scope())
        {
            foreach (var kernel in kernels)
            {
                if (WrapperEmitter.GetsLauncher(kernel))
                {
                    CudaTwoFormsLaunchEmitter.WriteFunctionFields(writer, kernel, moduleName);
                }
            }
        }

        writer.AppendLine();
    }

    /// <summary>Emits the warmup method and launch wrappers of one kernel.</summary>
    public static void WriteKernelMembers(SourceWriter writer, in KernelEmission kernel,
        LauncherAccessibilities accessibilities, bool isCheckedBuild, in TargetLimits targetLimits)
    {
        WrapperEmitter.WriteLayoutCheckedField(writer, kernel.Host.CudaLayoutGuards, kernel.MemberKey);
        WriteWarmupFunctionPointerMethod(writer, kernel);
        WriteLaunchMethod(writer, kernel, false, accessibilities.Launcher, isCheckedBuild, targetLimits);
        WriteLaunchMethod(writer, kernel, true, accessibilities.Pointer, isCheckedBuild, targetLimits);
        if (kernel.IsOverloaded)
        {
            TypedPointerLaunchEmitter.Write(writer, kernel, accessibilities.TypedPointer);
        }
    }

    private static void WriteLaunchMethod(SourceWriter writer, in KernelEmission kernel, bool isDevicePtr,
        Accessibility accessibility, bool isCheckedBuild, in TargetLimits targetLimits)
    {
        using var suppression = writer.WarningSuppressed(ManagedPointerWarning.Id, ManagedPointerWarning.Description);
        WrapperEmitter.WriteLaunchMethodSignature(writer, kernel, isDevicePtr, accessibility);
        using (writer.Scope())
        {
            // [WHY] A launcher with a slot may reject the launch (WriteCudaCaptureCheck), so it clears its out
            // parameters only once that check has passed
            var hasSlots = ArrayReferenceWriteBack.HasSlots(kernel.Host);
            LaunchAliasPlan aliases = default;
            if (!isDevicePtr)
            {
                WrapperEmitter.WriteLayoutGuards(writer, kernel.Host.CudaLayoutGuards, kernel.MemberKey);
                aliases = ArraySharingPlan.ForCuda(kernel.Host, isDevicePtr: false).Aliases;
                if (hasSlots)
                {
                    WrapperEmitter.WriteOutParametersSkipped(writer, kernel.Host, aliases);
                }
                else
                {
                    WrapperEmitter.WriteOutParametersAssigned(writer, kernel.Host, aliases);
                }
            }
            else
            {
                WrapperEmitter.WritePointerArrayArgumentChecks(writer, kernel.Host);
            }

            LaunchLimitEmitter.WriteCudaCheck(writer, kernel.Host);
            // [WHY] The capture check of a slot launcher comes before the auto result too, so that a rejected launch
            // allocates nothing and reports the capture rather than a result length that does not fit; the C# branch
            // then allocates its own, without CUDA
            var resultAfterCaptureCheck = hasSlots && kernel.Host.ReturnsValue;
            if (!resultAfterCaptureCheck)
            {
                AutoResultEmitter.WriteAllocation(writer, kernel.Host);
            }

            CSharpExecutionEmitter.WriteBranch(writer,
                CSharpExecutionPlan.CreateForCuda(kernel.Host, isDevicePtr, targetLimits),
                allocatesResult: resultAfterCaptureCheck);
            if (!isDevicePtr)
            {
                // After the C# execution, which assigns the caller's out variables itself. A launch that the capture
                // check rejects below gives them their value back (WriteOutPendingTry), so the caller sees them as they
                // were
                WrapperEmitter.WriteOutArraysCleared(writer, kernel.Host);
            }

            // A failure before the kernel ran gives the cleared out variables their value back
            // (a Ptr launcher clears nothing)
            using (isDevicePtr ? writer.Scope("", "") : ArrayReferenceWriteBack.WriteOutPendingTry(writer, kernel.Host))
            {
                writer.AppendLine(
                    $"using ({HostTypeNames.CudaContextScope} {GSharpInternalNames.Launcher.CudaContextScope} = new())");
                using (writer.Scope())
                {
                    // [WHY] First in the context: a rejected launch leaves the capture and the caller's variables as
                    // they were, so the check comes before the epoch (whose abort word a kernel node of the capture
                    // would clear), before any allocation or copy, and before the other out parameters are cleared
                    ArrayReferenceWriteBack.WriteCudaCaptureCheck(writer, kernel.Host);
                    if (resultAfterCaptureCheck)
                    {
                        AutoResultEmitter.WriteAllocation(writer, kernel.Host);
                    }

                    if (!isDevicePtr && hasSlots)
                    {
                        WrapperEmitter.WriteOutParametersCleared(writer, kernel.Host, aliases);
                    }

                    WriteCudaKernelCompilationCall(writer, kernel);
                    var sharing = ArraySharingPlan.ForCuda(kernel.Host, isDevicePtr);
                    var readsOwnRecord = KernelLaunchEmitter.ReadsOwnRecord(isDevicePtr, isCheckedBuild, kernel.Host);
                    KernelLaunchEmitter.WriteVariablesInitialization(writer, kernel.Host, sharing, isDevicePtr,
                        readsOwnRecord);

                    writer.AppendLine("try");
                    using (writer.Scope())
                    {
                        KernelLaunchEmitter.WriteMarshalAndLaunchKernel(
                            writer, kernel, sharing, isDevicePtr, isCheckedBuild);
                    }

                    writer.AppendLine("finally");
                    using (writer.Scope())
                    {
                        KernelLaunchEmitter.WriteCleanup(writer, kernel.Host, sharing, isDevicePtr, readsOwnRecord);
                    }

                    if (resultAfterCaptureCheck)
                    {
                        AutoResultEmitter.WriteReturn(writer, kernel.Host);
                    }
                }
            }

            if (!isDevicePtr)
            {
                ArrayReferenceWriteBack.WriteOutPendingCatch(writer, kernel.Host);
            }

            if (!resultAfterCaptureCheck)
            {
                AutoResultEmitter.WriteReturn(writer, kernel.Host);
            }
        }
    }

    private static void WriteWarmupFunctionPointerMethod(SourceWriter writer, in KernelEmission kernel)
    {
        writer.Append("/// <summary>Preloads the CUDA module and resolves the function pointer for this kernel ");
        writer.AppendLine("in the current CUDA context.</summary>");
        writer.Append($"public static void {KernelHostNames.GetWarmupMethodName(kernel.MemberKey)}() => ");
        WriteResolveFunction(writer, kernel);
        writer.AppendLine(";");
        writer.AppendLine();
    }

    /// <summary>
    /// Emits the warmup relays (<see cref="WarmupRelayPlan"/>) that go into the outer declaration
    /// <paramref name="outerIndex"/> of a kernel class.
    /// </summary>
    public static void WriteWarmupRelays(SourceWriter writer, EquatableArray<WarmupRelay> relays, int outerIndex)
    {
        foreach (var relay in relays)
        {
            if (relay.OuterIndex != outerIndex)
            {
                continue;
            }

            // internal static void <relay>() => <target type>.<target method>();
            writer.AppendGeneratedCodeAttributes();
            writer.AppendLine($"internal static void {relay.Name}() => {relay.TargetType}.{relay.TargetMethod}();");
        }
    }

    // The function is resolved per launch: a CUfunction belongs to the context its module was loaded in (#1307). Both
    // names are class-qualified, so a kernel parameter of the same name cannot shadow them.
    // <class>.__gsharp_host.__gsharp_functions.<field>.Resolve(<class>.__gsharp_host.__gsharp_sites.Table)
    private static void WriteResolveFunction(SourceWriter writer, in KernelEmission kernel)
    {
        var className = kernel.Host.ClassQualifiedName;
        var field = KernelHostNames.GetFunctionPointerFieldName(kernel.MemberKey);
        writer.Append($"{KernelHostNames.GetFunctionExpression(className, field)}.Resolve");
        using (writer.Parentheses())
        {
            if (!kernel.ErrorSites.IsDefaultOrEmpty)
            {
                writer.Append(KernelHostNames.GetErrorSitesExpression(className));
            }
        }
    }

    private static void WriteCudaKernelCompilationCall(SourceWriter writer, in KernelEmission kernel)
    {
        const string Func = GSharpInternalNames.Launcher.FunctionHandle;
        writer.Append($"global::System.IntPtr {Func} = ");
        WriteResolveFunction(writer, kernel);
        writer.AppendLine(";");

        // [WHY] sharedMemBytes above 48 KB needs the function's opt-in; a request the device cannot hold is rejected
        // with the kernel's name instead of the driver's bare CUDA_ERROR_INVALID_VALUE (#545)
        // A kernel marked [GpuKernel(AllowOversizedSharedMemory = true)] also asks for the oversized configuration
        writer.Append("global::Kassyi.GSharp.Runtime.Aot.DynamicSharedMemoryOptIn.Prepare");
        using (writer.Parentheses())
        {
            writer.Append(
                $"{Func}, sharedMemBytes, {SymbolDisplay.FormatLiteral(kernel.Host.MessageName, quote: true)}");
            writer.AppendIf(kernel.Host.AllowsOversizedSharedMemory, ", allowsOversizedSharedMemory: true");
        }

        writer.AppendLine(";");
        writer.AppendLine();
    }

    public static string GenerateModuleContextClass(string moduleName,
        EquatableArray<KernelWarmup> warmups)
    {
        var fatbinLiteral = SymbolDisplay.FormatLiteral(AotModuleNames.GetArtifactFileStem(moduleName) + ".gfatbin",
            quote: true);
        var moduleContextName = AotModuleNames.GetModuleContextName(moduleName);

        var writer = new SourceWriter();
        writer.AppendGeneratedFileHeader();
        writer.AppendLine("""
            using System;
            using System.Threading;

            namespace Kassyi.GSharp.Generated
            {
            """);
        writer.AppendGeneratedCodeAttributes();
        writer.AppendLine($$"""
            public static class {{moduleContextName}}
            {
            private static byte[]? s_fatbin;

            /// <summary>
            /// Reads the fatbin module of this assembly; the file is read once.
            /// </summary>
            public static byte[] GetFatbin()
            {
            byte[]? fatbin = global::System.Threading.Volatile.Read(ref s_fatbin);
            if (fatbin is not null) return fatbin;
            string baseDir = global::System.IO.Path.GetDirectoryName(typeof({{moduleContextName}}).Assembly.Location)
            ?? global::System.AppContext.BaseDirectory;
            string fatbinPath = global::System.IO.Path.Combine(baseDir, {{fatbinLiteral}});
            if (!global::System.IO.File.Exists(fatbinPath))
            {
            throw new global::System.InvalidOperationException($"AOT kernel binary was not found at '{fatbinPath}'.");
            }

            fatbin = global::System.IO.File.ReadAllBytes(fatbinPath);
            return global::System.Threading.Interlocked.CompareExchange(ref s_fatbin, fatbin, null) ?? fatbin;
            }

            /// <summary>
            /// Loads the fatbin module of this assembly into the current CUDA context if it is not loaded there yet.
            /// </summary>
            public static global::System.IntPtr GetOrLoadModule() => global::Kassyi.GSharp.Runtime.Aot.GpuKernelLoader.LoadModule(GetFatbin());

            /// <summary>
            /// Preloads the module and all function pointers for kernels in this assembly to eliminate lazy-loading latency.
            /// </summary>
            public static void Warmup()
            {
            // Force load the module first
            GetOrLoadModule();
            """);

        foreach (var warmup in warmups)
        {
            writer.AppendLine($"{warmup.Type}.{warmup.Method}();");
        }

        writer.AppendLine("}}}");

        return writer.ToString();
    }
}
