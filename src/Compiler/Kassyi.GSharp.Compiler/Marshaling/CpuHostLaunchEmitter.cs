using Kassyi.GSharp.Compiler.Models;
using Kassyi.GSharp.Compiler.Targets;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Emits the CPU host launch members of a kernel wrapper class: delegate, the copies of <c>[In]</c> arrays
/// (<see cref="CpuArrayCopyEmitter"/>), managed fallback (<see cref="ManagedFallbackEmitter"/>) and native call.
/// </summary>
internal static class CpuHostLaunchEmitter
{
    private const string ReferenceEqualsMethod = ArraySharingPlan.ReferenceEqualsMethod;
    /// <summary>
    /// The expression that names the path of the native library in a launcher: the field of the module context class
    /// through the using alias that <see cref="WrapperEmitter"/> declares in the file.
    /// </summary>
    internal const string ModulePathExpression =
        GSharpInternalNames.Launcher.ModuleContext + "." + AotModuleNames.NativeLibraryPathField;

    private const string FunctionHandle = GSharpInternalNames.Launcher.FunctionHandle;
    private const string PinnedHandle = GSharpInternalNames.Launcher.PinnedHandle;
    private const string GridBlockCount = GSharpInternalNames.Launcher.GridBlockCount;
    private const string ArrayPinningType = HostTypeNames.ArrayPinning;
    private const string AutoResult = GSharpInternalNames.ReturnValue.Buffer;

    /// <summary>
    /// Emits the managed source, the delegate declaration and the launchers of one kernel: <c>Launch{Kernel}</c>, the
    /// pointer launcher (<see cref="CpuPointerLaunchEmitter"/>) and, for an overloaded kernel, the typed pointer
    /// launcher (<see cref="TypedPointerLaunchEmitter"/>), as the CUDA dialect emits them.
    /// </summary>
    public static void WriteKernelMembers(SourceWriter writer, in KernelEmission kernel,
        LauncherAccessibilities accessibilities, in TargetLimits targetLimits,
        ManagedBarrierModel managedBarrierModel = ManagedBarrierModel.StateMachine)
    {
        var useStack = managedBarrierModel == ManagedBarrierModel.Stack && kernel.Host.SupportsManagedStack;
        var managedSource = useStack ? kernel.ManagedStackSource : kernel.ManagedCSharpSource;
        // No copy for a kernel that runs as the user's method or not at all on the managed path (GSH0119)
        writer.AppendLineIf(managedSource.Length > 0, managedSource);
        WrapperEmitter.WriteLayoutCheckedField(writer, kernel.Host.CpuLayoutGuards, kernel.MemberKey);
        var arguments = CpuNativeArgumentPlan.Create(kernel.Host);
        WriteCpuDelegateDeclaration(writer, kernel, arguments);
        WriteLaunchMethodCpu(writer, kernel, arguments, accessibilities.Launcher, targetLimits, useStack);
        CpuPointerLaunchEmitter.Write(writer, kernel, accessibilities.Pointer, targetLimits);
        if (kernel.IsOverloaded)
        {
            TypedPointerLaunchEmitter.Write(writer, kernel, accessibilities.TypedPointer);
        }
    }

    private static void WriteLaunchMethodCpu(SourceWriter writer, in KernelEmission kernel,
        in CpuNativeArgumentPlan arguments, Accessibility accessibility, in TargetLimits targetLimits, bool useStack)
    {
        using var suppression = writer.WarningSuppressed(ManagedPointerWarning.Id);
        WrapperEmitter.WriteLaunchMethodSignature(writer, kernel, false, accessibility);
        using (writer.Scope())
        {
            var sharing = ArraySharingPlan.ForCpu(kernel.Host);
            WrapperEmitter.WriteOutParametersAssigned(writer, kernel.Host, sharing.Aliases);
            ArrayReferenceWriteBack.WriteArgumentsBefore(writer, kernel.Host);
            LaunchLimitEmitter.WriteCpuCheck(writer, kernel.Host, targetLimits);
            AutoResultEmitter.WriteAllocation(writer, kernel.Host);
            CSharpExecutionEmitter.WriteBranch(writer, CSharpExecutionPlan.Create(kernel.Host, isDevicePtr: false));
            AliasGroupEmitter.WriteCpuInReferenceDeclarations(writer, sharing);
            HeldArrayWriteBack.WriteCpuOriginals(writer, kernel.Host, sharing);
            using (AliasGroupEmitter.WriteCpuHeldTry(writer, sharing.Aliases))
            {
                using (AliasGroupEmitter.WriteCpuGroups(writer, sharing))
                {
                    CpuArrayCopyEmitter.WriteKernelCopies(writer, sharing);
                }
            }

            AliasGroupEmitter.WriteCpuHeldRelease(writer, sharing.Aliases);

            ManagedFallbackEmitter.WriteManagedExecutionFallback(writer, kernel.Host, sharing, useStack);

            // [WHY] Only the native launcher reads the host bytes as the C++ layout; the managed fallback uses the values
            WrapperEmitter.WriteLayoutGuards(writer, kernel.Host.CpuLayoutGuards, kernel.MemberKey);
            WriteCpuDelegateGetOrCompile(writer, kernel);
            WriteCpuFixedBlocksAndInvoke(writer, kernel.Host, sharing, arguments.WithAliases(sharing.Aliases));
        }
    }

    // [UnmanagedFunctionPointer(Cdecl)] private unsafe delegate void <delegate>(<launch dimensions>, <arguments>);
    private static void WriteCpuDelegateDeclaration(SourceWriter writer, in KernelEmission kernel,
        in CpuNativeArgumentPlan arguments)
    {
        // Generate Delegate
        const string Interop = "global::System.Runtime.InteropServices.";
        writer.Append($"[{Interop}UnmanagedFunctionPointer({Interop}CallingConvention.Cdecl, ");
        writer.AppendLine($"CharSet = {Interop}CharSet.Unicode)]");
        writer.Append("private unsafe delegate void ");
        writer.Append(KernelHostNames.GetDelegateTypeName(kernel));
        using (writer.Parentheses())
        {
            writer.Append("uint gridDimX, uint gridDimY, uint gridDimZ, ");
            writer.Append("uint blockDimX, uint blockDimY, uint blockDimZ, ");
            writer.Append($"uint sharedMemBytes, long {GridBlockCount}");
            var parameters = kernel.Host.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                writer.Append($", {arguments.Arguments[i].TypeName} {parameters[i].Identifier}");
            }

            if (arguments.ResultTypeName is { } result)
            {
                writer.Append($", {result} {AutoResult}");
            }
        }

        writer.AppendLine(";");
        writer.AppendLine();
    }

    // namespace Kassyi.GSharp.Generated { internal static class GSharpModuleContext_<module>
    //     {
    //         public static readonly string NativeLibraryPath = CpuKernelLoader.ModulePath("<file stem>");
    //     } }
    // [WHY] The path is the same for every launcher of the assembly, so one class of its own holds it: a field of the
    // user's partial class would be initialized after the user's static initializers (the generated tree comes last),
    // and a launcher that one of them calls would read null. The class is only ever initialized by its own field
    // initializer, so no order of the user's types affects it. The stem is a plain string literal, which escapes a
    // quote or backslash
    internal static string GenerateModuleContextClass(string moduleName)
    {
        var fileStem = SymbolDisplay.FormatLiteral(AotModuleNames.GetArtifactFileStem(moduleName), quote: true);
        using var writer = new SourceWriter();
        writer.AppendGeneratedFileHeader();
        writer.AppendLine("namespace Kassyi.GSharp.Generated");
        using (writer.Scope())
        {
            writer.AppendGeneratedCodeAttributes();
            writer.AppendLine($"internal static class {AotModuleNames.GetModuleContextName(moduleName)}");
            using (writer.Scope())
            {
                writer.AppendLine(
                    $"public static readonly string {AotModuleNames.NativeLibraryPathField} = " +
                    $"{HostTypeNames.CpuKernelLoader}.ModulePath({fileStem});");
            }
        }

        return writer.ToString();
    }

    // using __gsharp_module = global::Kassyi.GSharp.Generated.GSharpModuleContext_<module>;
    internal static void WriteModuleContextAlias(SourceWriter writer, string moduleName) =>
        writer.AppendLine(
            $"using {GSharpInternalNames.Launcher.ModuleContext} = " +
            $"global::Kassyi.GSharp.Generated.{AotModuleNames.GetModuleContextName(moduleName)};");

    // <delegate> __gsharp_hfunc =
    //     CpuKernelLoader.LoadAotKernel<<delegate>>(
    //         "<export>", __gsharp_module.NativeLibraryPath[, <class>.__gsharp_host.__gsharp_sites.Table]);
    private static void WriteCpuDelegateGetOrCompile(SourceWriter writer, in KernelEmission kernel)
    {
        var delegateType = KernelHostNames.GetDelegateTypeName(kernel);
        writer.Append($"{delegateType} {FunctionHandle} = ");
        writer.Append($"{HostTypeNames.CpuKernelLoader}.LoadAotKernel<{delegateType}>");
        WriteLoadArguments(writer, kernel);
    }

    // ("<export>", __gsharp_module.NativeLibraryPath);                      (a kernel without error sites)
    // ("<export>", __gsharp_module.NativeLibraryPath, <class>.__gsharp_host.__gsharp_sites.Table);
    //                                     (the load registers the table, as RegisterErrorSites does)
    // [WHY] Whether the class has error sites is known here, so no launch tests the length of the table
    internal static void WriteLoadArguments(SourceWriter writer, in KernelEmission kernel)
    {
        writer.Append($"(\"{kernel.Host.LaunchExportName}\", {ModulePathExpression}");
        writer.AppendIf(!kernel.ErrorSites.IsDefaultOrEmpty,
            $", {KernelHostNames.GetErrorSitesExpression(kernel.Host.ClassQualifiedName)}");
        writer.AppendLine(");");
    }

    // <declarations>; try { <marshaling>; <fixed blocks and call>; <unmarshaling> } finally { <release> }
    // [WHY] Marshal_ pins the array fields of a converted struct or element and records each handle; this one finally
    // block frees them and returns the rented shadows after the call and the copy back, also when the marshaling, the
    // native call or its error check throws.
    private static void WriteCpuFixedBlocksAndInvoke(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing, in CpuNativeArgumentPlan arguments)
    {
        var parameters = kernel.Parameters;
        var hasConverted = false;
        var hostArrays = HeldArrayWriteBack.UsesHostArrays(kernel);
        HeldArrayWriteBack.WriteCpuDeclaration(writer, kernel);
        for (var i = 0; i < parameters.Length; i++)
        {
            hasConverted |= TryWriteConvertedDeclaration(writer, sharing, i, hostArrays);
        }

        hasConverted |= AutoResultEmitter.TryWriteCpuConvertedDeclaration(writer, kernel);
        AliasGroupEmitter.WriteCpuHandlesDeclaration(writer, sharing.Aliases);

        if (!hasConverted)
        {
            WriteFixedBlocksAndInvoke(writer, kernel, sharing, arguments, unmarshalAfterCall: false);
            AutoResultEmitter.WriteReturn(writer, kernel);
            return;
        }

        writer.AppendLine("try");
        using (writer.Scope())
        {
            // [WHY] The shadow of a converted T[] that a field of another parameter may hold is rented and recorded
            // before anything is marshaled, the groups of converted elements included, so that the field shares it
            // (HeldArrayWriteBack.WriteCpuEarlyRecord)
            for (var i = 0; i < parameters.Length; i++)
            {
                if (HeldArrayWriteBack.IsCpuRecordedEarly(kernel, sharing, i))
                {
                    WriteEarlyShadow(writer, sharing, i);
                }
            }

            AliasGroupEmitter.WriteCpuConversions(writer, sharing.Aliases, toDevice: true,
                HeldArrayWriteBack.Regions(kernel, isCuda: false));

            // [WHY] The same order as the CUDA launcher: an [Out] array that shares a shadow comes after the holders
            // that convert their elements into it (#721)

            for (var i = 0; i < parameters.Length; i++)
            {
                if (!sharing.IsMarshaledLast(i))
                {
                    WriteConvertedMarshal(writer, sharing, i, HeldArrayWriteBack.IsCpuRecordedEarly(kernel, sharing, i));
                }
            }

            for (var i = 0; i < parameters.Length; i++)
            {
                if (sharing.IsMarshaledLast(i))
                {
                    WriteConvertedMarshal(writer, sharing, i, rented: false);
                }
            }

            AutoResultEmitter.WriteCpuConvertedMarshal(writer, kernel);
            // [WHY] A launch whose arguments hold arrays unmarshals right after the call, before the kernel's error is
            // thrown: a field the kernel assigned before it failed is assigned, as in C# (HeldArrayWriteBack)
            WriteFixedBlocksAndInvoke(writer, kernel, sharing, arguments, unmarshalAfterCall: hostArrays);
            if (!hostArrays)
            {
                WriteUnmarshalBlock(writer, kernel, sharing);
            }
        }

        writer.AppendLine("finally");
        using (writer.Scope())
        {
            for (var i = 0; i < parameters.Length; i++)
            {
                WriteConvertedRelease(writer, sharing, i, hostArrays);
            }

            HeldArrayWriteBack.WriteCpuRelease(writer, kernel);

            AliasGroupEmitter.WriteCpuHandlesRelease(writer, sharing.Aliases, HeldArrayWriteBack.Regions(kernel, isCuda: false));

            AutoResultEmitter.WriteCpuConvertedRelease(writer, kernel);
        }

        AutoResultEmitter.WriteReturn(writer, kernel);
    }

    // Converted struct: <shadow> __gsharp_native_<ord> = default; List<IntPtr> __gsharp_allocated_ptrs_<ord> = new();
    // Converted array: byte[]? __gsharp_shadow_<ord> = null; List<IntPtr> __gsharp_allocated_ptrs_<ord> = new();
    //   int __gsharp_size_<ord> = checked(...);
    // byte[]? __gsharp_shared_shadow_<ord> = null;                         (a converted T[] that an earlier holder may share)
    // Returns whether it wrote the declarations of a converted parameter. The size is computed before the try block,
    // when nothing is allocated.
    private static bool TryWriteConvertedDeclaration(SourceWriter writer, in ArraySharingPlan sharing, int index,
        bool hostArrays)
    {
        var shape = sharing.Parameters[index];
        writer.AppendLineIf(sharing.HasShadowSource(index), $"byte[]? {KernelHostNames.GetLocal(LauncherLocal.SharedShadow, shape)} = null;");
        switch (shape)
        {
            case { IsCpuConvertedStruct: true, AotStructPath: { } shadow }:
                writer.AppendLine($"{shadow} {KernelHostNames.GetLocal(LauncherLocal.Native, shape)} = default;");
                WriteAllocatedPointerList(writer, shape, hostArrays);
                return true;
            case { IsCpuConvertedArray: true, Cpu.ConvertedElementAotStructPath: { } element }:
                writer.AppendLine($"byte[]? {KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} = null;");
                WriteAllocatedPointerList(writer, shape, hostArrays);
                writer.AppendLine($"int {KernelHostNames.GetLocal(LauncherLocal.Size, shape)} = checked({shape.LengthExpression} * sizeof({element}));");
                return true;
            default:
                return false;
        }
    }

    // Marshal_<S>(ref <name>, ref __gsharp_native_<ord>, false, __gsharp_allocated_ptrs_<ord>, hStream);                (converted struct)
    // __gsharp_shadow_<ord> = ArrayPool<byte>.Shared.Rent(__gsharp_size_<ord>); <spans>;                                (converted array)
    // for (...) Marshal_<E>(ref __gsharp_host_<ord>[i], ref __gsharp_native_<ord>[i], false, __gsharp_allocated_ptrs_<ord>, hStream); ([In] / in-out)
    // __gsharp_native_<ord>.Clear();                                       ([Out] of an element without array fields)
    // [WHY] The elements of an array differ in layout, so they are converted into a rented shadow array of the device
    // layout, which the kernel reads in place (the CUDA launcher copies the same shadow to the device). An [Out] element
    // with array fields is still marshaled: the kernel writes into its pinned arrays. A rented array holds the bytes of
    // an earlier use, so an [Out] shadow is cleared rather than left to the kernel.
    // A converted T[] that holds the array of a holder marshaled before it takes that shadow and fills nothing
    // (WriteSharedShadowLookup).
    // A member of a group of converted elements takes its group's buffer (AliasGroupEmitter.WriteCpuConversions), so it
    // rents and converts nothing of its own: if (!(<member>)) { <marshaling> }
    // <rented> is whether WriteEarlyShadow already rented the shadow (and took a shared one)
    private static void WriteConvertedMarshal(SourceWriter writer, in ArraySharingPlan sharing, int index, bool rented)
    {
        var shape = sharing.Parameters[index];
        var member = AliasGroupEmitter.CpuBufferPointer(sharing.Aliases, index);
        var marshals = shape.IsCpuConvertedStruct || shape.IsCpuConvertedArray;
        writer.AppendLineIf(member is not null && marshals, $"if (!({member?.Member}))");
        using var notMember = member is not null && marshals ? writer.Scope() : default;
        switch (shape)
        {
            case { IsCpuConvertedStruct: true, MarshalMethodName: { } marshal }:
                var nativeShadow = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
                var allocated = KernelHostNames.GetLocal(LauncherLocal.AllocatedPointers, shape);
                writer.AppendLine($"{marshal}({shape.RefArgument}, ref {nativeShadow}, {allocated}, hStream);");
                break;
            case { IsCpuConvertedArray: true } when sharing.HasShadowSource(index):
                var sharedShadow = KernelHostNames.GetLocal(LauncherLocal.SharedShadow, shape);
                if (!rented)
                {
                    WriteSharedShadowRent(writer, sharing, index);
                }

                ConvertedArrayEmitter.WriteShadowAndHostSpans(writer, shape, shape.Cpu);
                writer.AppendLine($"if ({sharedShadow} == null)");
                using (writer.Scope())
                {
                    WriteConvertedElements(writer, sharing, index);
                }

                break;
            case { IsCpuConvertedArray: true }:
                writer.AppendLineIf(!rented, $"{KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} = global::System.Buffers.ArrayPool<byte>.Shared.Rent({KernelHostNames.GetLocal(LauncherLocal.Size, shape)});");
                ConvertedArrayEmitter.WriteShadowAndHostSpans(writer, shape, shape.Cpu);
                WriteConvertedElements(writer, sharing, index);
                break;
        }
    }

    // [if (!(<member>))] { <the shadow rented, or the shared one taken>; <recorded> }
    // [WHY] Before any element or struct is marshaled: a field that holds the same array then finds the shadow
    // (HeldArrayWriteBack.WriteCpuEarlyRecord), and WriteConvertedMarshal converts the elements into it afterwards
    private static void WriteEarlyShadow(SourceWriter writer, in ArraySharingPlan sharing, int index)
    {
        var shape = sharing.Parameters[index];
        var member = AliasGroupEmitter.CpuBufferPointer(sharing.Aliases, index);
        writer.AppendLineIf(member is not null, $"if (!({member?.Member}))");
        using var notMember = member is not null ? writer.Scope() : default;
        if (sharing.HasShadowSource(index))
        {
            WriteSharedShadowRent(writer, sharing, index);
        }
        else
        {
            writer.AppendLine($"{KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} = global::System.Buffers.ArrayPool<byte>.Shared.Rent({KernelHostNames.GetLocal(LauncherLocal.Size, shape)});");
        }

        HeldArrayWriteBack.WriteCpuEarlyRecord(writer, shape, sharing);
    }

    // __gsharp_shared_shadow_<ord> = <lookup>; __gsharp_shadow_<ord> = __gsharp_shared_shadow_<ord> ?? ArrayPool<byte>.Shared.Rent(...);
    private static void WriteSharedShadowRent(SourceWriter writer, in ArraySharingPlan sharing, int index)
    {
        var shape = sharing.Parameters[index];
        WriteSharedShadowLookup(writer, sharing, index);
        writer.AppendLine(
            $"{KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} = {KernelHostNames.GetLocal(LauncherLocal.SharedShadow, shape)} ?? global::System.Buffers.ArrayPool<byte>.Shared.Rent({KernelHostNames.GetLocal(LauncherLocal.Size, shape)});");
    }

    // An [Out] array of elements without array fields is cleared instead of converted (ArraySharingPlan.CopiesIn)
    private static void WriteConvertedElements(SourceWriter writer, in ArraySharingPlan sharing, int index)
    {
        var shape = sharing.Parameters[index];
        if (!sharing.CopiesIn(index))
        {
            writer.AppendLine($"{KernelHostNames.GetLocal(LauncherLocal.Native, shape)}.Clear();");
        }
        else
        {
            ConvertedArrayEmitter.WriteElementMarshalLoop(writer, shape, shape.Cpu, KernelHostNames.GetLocal(LauncherLocal.AllocatedPointers, shape));
        }
    }

    // __gsharp_shared_shadow_<ord> = ReferenceEquals(<name>, <earlier>) ? __gsharp_shadow_<earlier> : ... : null;
    // [WHY] Converted arguments that hold one array share one shadow, which the native kernel reads and writes in place,
    // as the CUDA launcher gives them one device region (#721). The first holder converts the elements into it; an [Out]
    // holder comes last, so that it never clears what an earlier holder converted. Every holder that copies back reads
    // the same shadow, so the host elements get the same values.
    private static void WriteSharedShadowLookup(SourceWriter writer, in ArraySharingPlan sharing, int index)
    {
        var shape = sharing.Parameters[index];
        writer.Append($"{KernelHostNames.GetLocal(LauncherLocal.SharedShadow, shape)} = ");
        for (var k = 0; k < sharing.Parameters.Length; k++)
        {
            if (sharing.IsShadowSource(index, k))
            {
                var source = sharing.Parameters[k];
                writer.Append(
                    $"{ReferenceEqualsMethod}({shape.Identifier}, {source.Identifier}) ? {KernelHostNames.GetLocal(LauncherLocal.Shadow, source)} : ");
            }
        }

        writer.AppendLine("null;");
    }

    // The unmarshaling of the converted arguments, the groups of converted elements and the converted result (an
    // unmanaged type, which holds no array: KernelDeclaration.HasLaunchableReturnType)
    private static void WriteUnmarshalBlock(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        var regions = HeldArrayWriteBack.CpuRegions(kernel);
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            WriteConvertedUnmarshal(writer, sharing, i, regions);
        }

        AliasGroupEmitter.WriteCpuConversions(writer, sharing.Aliases, toDevice: false, regions);
        AutoResultEmitter.WriteCpuConvertedUnmarshal(writer, kernel);
    }

    // Unmarshal_<S>(ref <name>, ref __gsharp_native_<ord>, [<regions>, ]hStream);                                     (converted struct)
    // for (...) Unmarshal_<E>(ref __gsharp_host_<ord>[i], ref __gsharp_native_<ord>[i], [<regions>, ]hStream);  (converted array, copied back)
    // <regions> (HeldArrayWriteBack.CpuRegions) only for a kernel whose caller can see an array it assigned.
    // The array goes through the spans that the marshaling declared in the same try block.
    // [WHY] A struct by value is unmarshaled as well: its own fields go back only to Launch's copy, but an array field
    // whose elements are converted shares the caller's array, whose elements must get the kernel's writes. With
    // <regions>, a struct by value that holds arrays takes UnmarshalArrays_ instead, as an in struct does: C# discards
    // what the kernel assigned to its fields, so they are not resolved (an array that is none of the launch's, such as
    // a static table, is no error), and the elements go back from the address each array had before the launch
    // A member of a group of converted elements is unmarshaled with its group (AliasGroupEmitter.WriteCpuConversions)
    private static void WriteConvertedUnmarshal(SourceWriter writer, in ArraySharingPlan sharing, int index,
        string? regions)
    {
        var shape = sharing.Parameters[index];
        var member = AliasGroupEmitter.CpuBufferPointer(sharing.Aliases, index);
        var unmarshals = shape.IsCpuConvertedStruct ||
            shape is { IsCpuConvertedArray: true, IsCopiedOut: true, IsReadOnlyContainer: false };
        writer.AppendLineIf(member is not null && unmarshals, $"if (!({member?.Member}))");
        using var notMember = member is not null && unmarshals ? writer.Scope() : default;
        switch (shape)
        {
            case { IsCpuConvertedStruct: true, TakesInReference: false, IsByRef: false, UnmarshalArraysMethodName: { } byValue }
                when regions is not null:
                var nativeByValue = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
                writer.AppendLine($"{byValue}(in {shape.Identifier}, ref {nativeByValue}, {regions}, hStream);");
                break;
            case { IsCpuConvertedStruct: true, TakesInReference: false, UnmarshalMethodName: { } unmarshal }:
                var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
                writer.AppendLine(
                    $"{unmarshal}(ref {shape.Identifier}, ref {native}, {HeldArrayWriteBack.UnmarshalTail(regions)});");
                break;
            case { IsCpuConvertedStruct: true, TakesInReference: true, UnmarshalArraysMethodName: { } unmarshalArrays }:
                var nativeArrays = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
                writer.AppendLine(
                    $"{unmarshalArrays}(in {shape.Identifier}, ref {nativeArrays}, {HeldArrayWriteBack.UnmarshalTail(regions)});");
                break;
            case { IsCpuConvertedArray: true, IsCopiedOut: true, IsReadOnlyContainer: false }:
                // The spans of the marshaling are in its own scope for a member of a group
                if (member is not null)
                {
                    ConvertedArrayEmitter.WriteShadowAndHostSpans(writer, shape, shape.Cpu);
                }

                // [WHY] A field that holds the same array walks its shadow too (HeldArrayResolution.ClaimCopyBack): the
                // second walk would read elements whose array fields the first one already assigned; a field holds a T[].
                // A null argument (an out array, an optional one) has nothing to walk and claims nothing
                var claims = regions is not (null or "null") && shape.Container == ArrayContainerKind.Array;
                var before = ArrayReferenceWriteBack.ValueBefore(shape);
                var claim = $"{before} is not null && {HostTypeNames.HeldArrayResolution}.ClaimCopyBack({regions}, {before})";
                // [WHY] An [Out] array that copies nothing in has a shadow of its own, which no field shares
                // (HeldArrayWriteBack.IsCpuRecordedEarly), and it holds the kernel's writes through the argument: it
                // claims the array, so that a field after it does not copy its unchanged shadow back, and walks its
                // shadow even when a field before it claimed. Its elements hold no arrays (ArraySharingPlan.CopiesIn),
                // so the second walk assigns no field twice
                var walksAlways = claims && !sharing.CopiesIn(index);
                writer.AppendLineIf(walksAlways, $"_ = {claim};");
                writer.AppendLineIf(claims && !walksAlways, $"if ({claim})");
                using (claims && !walksAlways ? writer.Scope() : default)
                {
                    ConvertedArrayEmitter.WriteElementUnmarshalLoop(writer, shape, shape.Cpu, regions);
                }

                break;
        }
    }

    // foreach (IntPtr __gsharp_handle in __gsharp_allocated_ptrs_<ord>) GCHandle.FromIntPtr(__gsharp_handle).Free();
    // if (__gsharp_shadow_<ord> != null) ArrayPool<byte>.Shared.Return(__gsharp_shadow_<ord>);                        (converted array)
    // A shared shadow goes back to the pool from its owner only: ... && __gsharp_shared_shadow_<ord> == null
    private static void WriteConvertedRelease(SourceWriter writer, in ArraySharingPlan sharing, int index,
        bool hostArrays)
    {
        var shape = sharing.Parameters[index];
        var notShared = sharing.HasShadowSource(index) ? $" && {KernelHostNames.GetLocal(LauncherLocal.SharedShadow, shape)} == null" : "";
        switch (shape)
        {
            case { IsCpuConvertedStruct: true }:
                WriteHandleRelease(writer, shape, hostArrays);
                break;
            case { IsCpuConvertedArray: true }:
                var shadow = KernelHostNames.GetLocal(LauncherLocal.Shadow, shape);
                WriteHandleRelease(writer, shape, hostArrays);
                writer.AppendLine(
                    $"if ({shadow} != null{notShared}) global::System.Buffers.ArrayPool<byte>.Shared.Return({shadow});");
                break;
        }
    }

    // List<IntPtr> __gsharp_allocated_<ord> = new();
    // List<IntPtr> __gsharp_allocated_<ord> = __gsharp_host_arrays;   (a launch that keeps a HostArrayRegions)
    private static void WriteAllocatedPointerList(SourceWriter writer, in KernelParameterShape shape,
        bool hostArrays) =>
        writer.AppendLine(
            $"{HostTypeNames.PointerList} {KernelHostNames.GetLocal(LauncherLocal.AllocatedPointers, shape)} = " +
            (hostArrays ? GSharpInternalNames.Launcher.HostArrays : "new()") + ";");

    // foreach (IntPtr <handle> in __gsharp_allocated_<ord>) GCHandle.FromIntPtr(<handle>).Free();
    // (none for a launch whose lists are its HostArrayRegions, which HeldArrayWriteBack.WriteCpuRelease frees once)
    private static void WriteHandleRelease(SourceWriter writer, in KernelParameterShape shape, bool hostArrays)
    {
        if (hostArrays)
        {
            return;
        }

        var pointers = KernelHostNames.GetLocal(LauncherLocal.AllocatedPointers, shape);
        writer.Append($"foreach ({HostTypeNames.IntPtr} {PinnedHandle} in {pointers}) ");
        writer.AppendLine($"{HostTypeNames.GCHandle}.FromIntPtr({PinnedHandle}).Free();");
    }

    private static void WriteFixedBlocksAndInvoke(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing, in CpuNativeArgumentPlan arguments, bool unmarshalAfterCall)
    {
        var hasFixed = false;

        foreach (var shape in kernel.Parameters)
        {
            var pinned = KernelHostNames.GetLocal(LauncherLocal.Pinned, shape);
            // [WHY] fixed (T* p = <array or span>) gives a null pointer for an empty array, which the device would read
            // as null; the pinnable reference is null only when there is no array (ArrayPinning)
            if (shape.IsCpuConvertedArray)
            {
                var shadow = KernelHostNames.GetLocal(LauncherLocal.Shadow, shape);
                writer.AppendLine($"fixed (byte* {pinned} = &{ArrayPinningType}.GetPinnableReference({shadow}))");
                hasFixed = true;
            }
            else if (shape is { IsArray: true, ElementTypeName: { } elementType })
            {
                writer.AppendLine($"fixed ({elementType}* {pinned} = &{shape.PinnableReferenceExpression})");
                hasFixed = true;
            }
            else if (shape.IsCpuConvertedStruct is false && (shape.IsByRef || shape.TakesInReference && shape.IsCpuValueStruct))
            {
                var target = sharing.TakesInReferenceGroupCopy(shape.Ordinal)
                    ? KernelHostNames.GetLocal(LauncherLocal.AliasReference, shape)
                    : shape.Identifier;
                writer.AppendLine($"fixed ({shape.TypeName}* {pinned} = &{target})");
                hasFixed = true;
            }
        }

        hasFixed |= AutoResultEmitter.TryWriteCpuFixed(writer, kernel);

        if (hasFixed)
        {
            using (writer.Scope())
            {
                CpuNativeCallEmitter.WriteNullableProxies(writer, kernel, arguments, copyCallerProxy: false);
                ArrayReferenceWriteBack.WriteCpuSlots(writer, kernel, arguments, copyCallerProxy: false);
                WriteCallAndUnmarshal(writer, kernel, sharing, arguments, unmarshalAfterCall);
                // Inside the fixed statements: the write-back compares the pinned addresses the call passed
                ArrayReferenceWriteBack.WriteCpuAssignments(writer, kernel, arguments, isPointerLauncher: false);
            }
        }
        else
        {
            WriteCallAndUnmarshal(writer, kernel, sharing, arguments, unmarshalAfterCall);
        }
    }

    // <call>;
    // [try { <record the T[] arguments>; <unmarshal> } catch { ThrowIfNativeError; throw; }
    //  ThrowIfNativeError; <regions>.ThrowIfUnresolved("<kernel>");]
    // [WHY] The kernel's own error wins over one that the unmarshaling of what a failed kernel left raises
    private static void WriteCallAndUnmarshal(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan sharing, in CpuNativeArgumentPlan arguments, bool unmarshalAfterCall)
    {
        CpuNativeCallEmitter.WriteCall(writer, kernel, arguments, checkError: !unmarshalAfterCall);
        if (!unmarshalAfterCall)
        {
            return;
        }

        writer.AppendLine("try");
        using (writer.Scope())
        {
            HeldArrayWriteBack.WriteCpuArgumentRecords(writer, kernel, arguments, sharing);
            WriteUnmarshalBlock(writer, kernel, sharing);
        }

        writer.AppendLine("catch");
        using (writer.Scope())
        {
            CpuNativeCallEmitter.WriteErrorCheck(writer);
            writer.AppendLine("throw;");
        }

        CpuNativeCallEmitter.WriteErrorCheck(writer);
        HeldArrayWriteBack.WriteThrowIfUnresolved(writer, kernel, HeldArrayWriteBack.CpuRegions(kernel));
    }
}
