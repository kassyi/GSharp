namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Emits the element-by-element conversion of an array-like parameter whose element lays out differently on the device,
/// for the CUDA launcher (<see cref="KernelLaunchEmitter"/>) and the CPU launcher (<see cref="CpuHostLaunchEmitter"/>).
/// </summary>
/// <remarks>
/// Both launchers convert the elements into a shadow array of the device layout, rented from <c>ArrayPool</c>. They differ
/// only in the <see cref="ParameterTransfer"/> (<see cref="KernelParameterShape.Cuda"/> or
/// <see cref="KernelParameterShape.Cpu"/>) and in what they do with the shadow: the CUDA launcher copies it to the
/// device, the CPU launcher passes it to the native kernel.
/// </remarks>
internal static class ConvertedArrayEmitter
{
    // for (int __gsharp_index_<ord> = 0; __gsharp_index_<ord> < __gsharp_native_<ord>.Length; __gsharp_index_<ord>++)
    private static void WriteElementLoopHeader(SourceWriter writer, in KernelParameterShape shape)
    {
        var index = KernelHostNames.GetLocal(LauncherLocal.ElementIndex, shape);
        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        writer.AppendLine($"for (int {index} = 0; {index} < {native}.Length; {index}++)");
    }

    // Span<<element shadow>> __gsharp_native_<ord> = MemoryMarshal.Cast<byte, <element shadow>>(
    //     __gsharp_shadow_<ord>.AsSpan(0, __gsharp_size_<ord>));
    // Span<<element>> __gsharp_host_<ord> = <argument span>;                     (ReadOnlySpan for a read-only container)
    // __gsharp_native_<ord> spans the rented bytes in the device layout; __gsharp_host_<ord> spans the argument, or
    // <hostSpan> (the caller's array as the launch passed it, for the copy back)
    internal static void WriteShadowAndHostSpans(SourceWriter writer, in KernelParameterShape shape,
        in ParameterTransfer transfer, string? hostSpan = null)
    {
        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        var shadow = KernelHostNames.GetLocal(LauncherLocal.Shadow, shape);
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var host = KernelHostNames.GetLocal(LauncherLocal.HostSpan, shape);
        var shadowPath = GetElementShadowPath(shape, transfer);
        writer.Append($"{HostTypeNames.Span}<{shadowPath}> {native} = ");
        writer.Append($"global::System.Runtime.InteropServices.MemoryMarshal.Cast<byte, {shadowPath}>");
        writer.AppendLine($"({shadow}.AsSpan(0, {size}));");
        var span = shape.IsReadOnlyContainer ? HostTypeNames.ReadOnlySpan : HostTypeNames.Span;
        var element = GetElementTypeName(shape);
        writer.AppendLine($"{span}<{element}> {host} = {hostSpan ?? shape.SpanExpression};");
    }

    // for (...) { Marshal_<E>(ref __gsharp_host_<ord>[__gsharp_index_<ord>], ref __gsharp_native_<ord>[__gsharp_index_<ord>], false, <allocations>,
    // hStream); }, through the spans of WriteShadowAndHostSpans. <allocations> records what Marshal_ allocates: the CUDA
    // launcher's DeviceArrayRegions, or the CPU launcher's list of GCHandles of the parameter.
    internal static void WriteElementMarshalLoop(SourceWriter writer, in KernelParameterShape shape,
        in ParameterTransfer transfer, string allocations)
    {
        var index = KernelHostNames.GetLocal(LauncherLocal.ElementIndex, shape);
        var host = KernelHostNames.GetLocal(LauncherLocal.HostSpan, shape);
        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        WriteElementLoopHeader(writer, shape);
        using (writer.Scope())
        {
            var hostElement = $"{host}[{index}]";
            if (shape.IsReadOnlyContainer)
            {
                // A read-only container gives no ref to its element; Marshal_ only reads its copy
                var elementLocal = KernelHostNames.GetLocal(LauncherLocal.Element, shape);
                writer.AppendLine($"{GetElementTypeName(shape)} {elementLocal} = {host}[{index}];");
                hostElement = elementLocal;
            }

            writer.AppendLine(
                $"{transfer.ConvertedElementMarshalMethodName}(ref {hostElement}, " +
                $"ref {native}[{index}], {allocations}, hStream);");
        }
    }

    // for (...) { Unmarshal_<E>(ref __gsharp_host_<ord>[__gsharp_index_<ord>], ref __gsharp_native_<ord>[__gsharp_index_<ord>], [<launch arrays>, ]hStream); },
    // through the spans of WriteShadowAndHostSpans; <launch arrays> is the launcher's ILaunchArrayRegions, or the text
    // null, for the overload that resolves the arrays the kernel assigned; none (null) for the other one
    internal static void WriteElementUnmarshalLoop(SourceWriter writer, in KernelParameterShape shape,
        in ParameterTransfer transfer, string? launchArrays)
    {
        var index = KernelHostNames.GetLocal(LauncherLocal.ElementIndex, shape);
        var host = KernelHostNames.GetLocal(LauncherLocal.HostSpan, shape);
        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        WriteElementLoopHeader(writer, shape);
        using (writer.Scope())
        {
            writer.AppendLine(
                $"{transfer.ConvertedElementUnmarshalMethodName}(ref {host}[{index}], " +
                $"ref {native}[{index}], {HeldArrayWriteBack.UnmarshalTail(launchArrays)});");
        }
    }

    /// <summary>The <c>AotContexts</c> path of the converted element of <paramref name="shape"/>.</summary>
    internal static string GetElementShadowPath(in KernelParameterShape shape, in ParameterTransfer transfer) =>
        transfer.ConvertedElementAotStructPath ??
        throw new InvalidOperationException($"Parameter '{shape.Identifier}' is not a converted array.");

    // The fully qualified element type of an array-like parameter
    internal static string GetElementTypeName(in KernelParameterShape shape) =>
        shape.ElementTypeName ??
        throw new InvalidOperationException($"Parameter '{shape.Identifier}' is not an array-like type.");
}
