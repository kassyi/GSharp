namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Emits the call of the CPU native launcher export, which both CPU launchers make: the delegate of
/// <c>Launch{Kernel}</c> (<see cref="CpuHostLaunchEmitter"/>) and the function pointer of <c>Launch{Kernel}Ptr</c>
/// (<see cref="CpuPointerLaunchEmitter"/>), each argument in the form <see cref="CpuNativeArgumentPlan"/> chose.
/// </summary>
internal static class CpuNativeCallEmitter
{
    private const string FunctionHandle = GSharpInternalNames.Launcher.FunctionHandle;
    private const string ModulePath = CpuHostLaunchEmitter.ModulePathExpression;
    private const string GridBlockCount = GSharpInternalNames.Launcher.GridBlockCount;

    // __gsharp_hfunc(<launch dimensions>, __gsharp_launch_block_count, <arguments>[, p___gsharp_auto_result]);
    // CpuKernelLoader.ThrowIfNativeError(__gsharp_module.NativeLibraryPath);
    // A launcher with slots takes the error instead and throws it after it gave the caller what the kernel assigned:
    // Exception? __gsharp_launch_failure = CpuKernelLoader.TakeNativeError(__gsharp_module.NativeLibraryPath); (ArrayReferenceWriteBack)
    // The call of the delegate of Launch{Kernel} and of the function pointer of Launch{Kernel}Ptr
    internal static void WriteCall(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments, bool takesError)
    {
        writer.Append(FunctionHandle);
        using (writer.Parentheses())
        {
            // The native launcher places the dynamic shared memory declarations in sharedMemBytes (#544) and runs the
            // number of blocks that the launch check counted in 64 bits (#805)
            writer.Append("gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, ");
            writer.Append($"sharedMemBytes, {GridBlockCount}");

            var parameters = kernel.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                writer.Append(", ");
                if (ArrayReferenceWriteBack.SharesSlot(kernel, i))
                {
                    // The slot of an earlier parameter when the caller passed one variable for both
                    writer.Append(KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, parameters[i]));
                    continue;
                }

                WriteArgument(writer, parameters[i], arguments.Arguments[i]);
            }

            writer.AppendIf(arguments.ResultTypeName is not null, $", {AutoResultEmitter.PinnedAutoResult}");
        }

        writer.AppendLine(";");
        if (takesError)
        {
            ArrayReferenceWriteBack.WriteCpuFailure(writer, ModulePath);
            return;
        }

        writer.AppendLine($"{HostTypeNames.CpuKernelLoader}.ThrowIfNativeError({ModulePath});");
    }

    // The argument in the form that CpuNativeArgumentPlan chose
    // [WHY] A switch statement, not a switch expression: each form is written straight into the writer, so no argument
    // string is built (transpiler-emission.md section 1)
    // <group> of the argument is the member test and buffer address of a converted member of a group of overlapping
    // arguments, which the native kernel takes instead of the member's own shadow
    private static void WriteArgument(SourceWriter writer, in KernelParameterShape shape,
        in CpuNativeArgument argument)
    {
        switch (argument.Form)
        {
            case CpuNativeArgumentForm.NullableProxyAddress:
                writer.Append($"&{KernelHostNames.GetLocal(LauncherLocal.NullableProxy, shape)}");
                break;
            case CpuNativeArgumentForm.ArrayProxy:
                WriteArrayProxy(writer, shape, argument.Group);
                break;
            case CpuNativeArgumentForm.ShadowAddress:
                writer.AppendIf(argument.Group is not null,
                    $"{argument.Group?.Member} ? ({shape.AotStructPath}*){argument.Group?.Pointer} : ");
                writer.Append($"&{KernelHostNames.GetLocal(LauncherLocal.Native, shape)}");
                break;
            case CpuNativeArgumentForm.SlotAddress:
                writer.Append($"&{KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape)}");
                break;
            case CpuNativeArgumentForm.PinnedAddress:
                writer.Append(KernelHostNames.GetLocal(LauncherLocal.Pinned, shape));
                break;
            case CpuNativeArgumentForm.ValueAddress:
                // The parameter of Launch is a value parameter, a fixed variable whose address needs no pinning
                writer.Append($"&{shape.Identifier}");
                break;
            case CpuNativeArgumentForm.ProxyCopy:
                WriteProxyCopy(writer, shape.Identifier);
                break;
            case CpuNativeArgumentForm.PointerCast:
                writer.Append($"({argument.TypeName}){shape.Identifier}");
                break;
            case CpuNativeArgumentForm.BooleanByte:
                writer.Append($"{shape.Identifier} ? (byte)1 : (byte)0");
                break;
            case CpuNativeArgumentForm.CharCode:
                writer.Append($"(ushort){shape.Identifier}");
                break;
            default:
                writer.Append(shape.Identifier);
                break;
        }
    }

    // Nullable<GSharpArrayProxy> __gsharp_nullable_<ord> = <name>.HasValue ? <proxy> : null;   (Memory<T>? and the like)
    // <proxy> is the pinned array's proxy of Launch{Kernel}, or with <copyCallerProxy> the copy of <name>.Value of
    // Launch{Kernel}Ptr
    // [WHY] The native launcher takes System_Nullable<GSharpArray<T>> by address; HasValue is the C# value's own, so a
    // default Memory<T> passes as a null array that has a value
    internal static void WriteNullableProxies(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments, bool copyCallerProxy)
    {
        var parameters = kernel.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (arguments.Arguments[i].Form != CpuNativeArgumentForm.NullableProxyAddress)
            {
                continue;
            }

            var shape = parameters[i];
            var local = KernelHostNames.GetLocal(LauncherLocal.NullableProxy, shape);
            writer.Append($"global::System.Nullable<{HostTypeNames.ArrayProxy}> {local} = ");
            writer.Append($"{shape.Identifier}.HasValue ? ");
            if (copyCallerProxy)
            {
                WriteProxyCopy(writer, shape.Identifier + ".Value");
            }
            else
            {
                WriteArrayProxy(writer, shape, arguments.Arguments[i].Group);
            }

            writer.AppendLine(" : null;");
        }
    }

    // new GSharpArrayProxy { Data = <proxy>.Data, Length = <proxy>.Length }
    // [WHY] The reserved Flags of the caller's proxy stay behind: every launcher passes them as 0
    internal static void WriteProxyCopy(SourceWriter writer, string proxy) =>
        writer.Append($"new {HostTypeNames.ArrayProxy} {{ Data = {proxy}.Data, Length = {proxy}.Length }}");

    // An argument passed as it is:
    // new GSharpArrayProxy { Data = (IntPtr)__gsharp_p_<ord>, Length = <length> }
    // A converted array:
    // new GSharpArrayProxy { Data = <null test> ? IntPtr.Zero : (IntPtr)__gsharp_p_<ord>, Length = <length> }
    // [WHY] The shadow of a null array is an empty rented array, whose pinned address is not null
    // A converted member of a group: ... : <member> ? <buffer address> : (IntPtr)__gsharp_p_<ord> ...
    internal static void WriteArrayProxy(SourceWriter writer, in KernelParameterShape shape,
        (string Member, string Pointer)? group)
    {
        writer.Append($"new {HostTypeNames.ArrayProxy} {{ Data = ");
        WriteArrayProxyData(writer, shape, group);
        writer.Append($", Length = {shape.LengthExpression} }}");
    }

    /// <summary>
    /// The <c>Data</c> of the proxy of <see cref="WriteArrayProxy"/>: the address of the elements the native kernel
    /// reads, which a <c>ref</c> / <c>out</c> array's write-back compares (<see cref="ArrayReferenceWriteBack"/>).
    /// </summary>
    internal static void WriteArrayProxyData(SourceWriter writer, in KernelParameterShape shape,
        (string Member, string Pointer)? group)
    {
        var pinned = KernelHostNames.GetLocal(LauncherLocal.Pinned, shape);
        writer.AppendIf(shape.IsCpuConvertedArray, $"{shape.NullTestExpression} ? {HostTypeNames.IntPtr}.Zero : ");
        writer.AppendIf(group is not null, $"{group?.Member} ? {group?.Pointer} : ");
        writer.Append($"({HostTypeNames.IntPtr}){pinned}");
    }
}
