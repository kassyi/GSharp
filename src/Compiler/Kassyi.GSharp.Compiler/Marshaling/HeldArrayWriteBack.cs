namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Writes the launcher side of giving the caller the arrays a kernel assigned to the <c>T[]</c> fields of its struct
/// arguments, and of finding an array that a struct argument holds for a <c>ref</c> / <c>out</c> array parameter
/// (<see cref="ArrayReferenceWriteBack"/>).
/// </summary>
/// <remarks>
/// The device cannot create an array, so an array the kernel assigned is one the launch passed: an array argument, or
/// an array that a struct argument holds, at any depth. Each launch that marshals such arrays records them with the
/// address the kernel saw before it runs (<c>ILaunchArrayRegions</c>: the CUDA <c>DeviceArrayRegions</c>, which
/// <c>Marshal_</c> fills already, and the CPU <c>HostArrayRegions</c>, which is also the list of the handles that
/// <c>Marshal_</c> pins the arrays with), and the generated <c>Unmarshal_</c> methods resolve a reassigned field
/// against it (<c>HeldArrayResolution</c>). A launch of a kernel whose caller cannot see such an assignment
/// (<see cref="HeldArrayGate"/>) writes none of this.
/// </remarks>
internal static class HeldArrayWriteBack
{
    private const string HostArrays = GSharpInternalNames.Launcher.HostArrays;

    /// <summary>
    /// Whether the CPU launcher of <paramref name="kernel"/> keeps a <c>HostArrayRegions</c>: the kernel's caller can
    /// see an array it assigned (<see cref="HeldArrayGate"/>), and the launcher marshals a converted struct, array or
    /// result (the ones that have a list of pinned handles).
    /// </summary>
    public static bool UsesHostArrays(in KernelHostModel kernel) =>
        kernel.ResolvesHeldArrays &&
        (kernel.IsCpuConvertedReturn ||
         kernel.Parameters
             .AsStackEnumerable()
             .Any(static shape => shape.IsCpuConvertedStruct || shape.IsCpuConvertedArray));

    // foreach (IntPtr <handle> in __gsharp_host_arrays) GCHandle.FromIntPtr(<handle>).Free();
    /// <summary>
    /// Frees, in the CPU launcher's <c>finally</c> block, the handles that <c>Marshal_</c> pinned into the launch's
    /// <c>HostArrayRegions</c>, which every argument's list of handles is (<see cref="UsesHostArrays(in KernelHostModel)"/>).
    /// </summary>
    public static void WriteCpuRelease(SourceWriter writer, in KernelHostModel kernel)
    {
        if (!UsesHostArrays(kernel))
        {
            return;
        }

        const string Handle = GSharpInternalNames.Launcher.PinnedHandle;
        writer.Append($"foreach ({HostTypeNames.IntPtr} {Handle} in {HostArrays}) ");
        writer.AppendLine($"{HostTypeNames.GCHandle}.FromIntPtr({Handle}).Free();");
    }

    // <regions>.ThrowIfUnresolved("<kernel>");
    /// <summary>
    /// Throws, after the launch's own error, the error of a field to which the kernel assigned an array that is none of
    /// the launch's; <paramref name="regions"/> is the launcher's <c>ILaunchArrayRegions</c>, or <see langword="null"/>
    /// for a launcher that keeps none.
    /// </summary>
    public static void WriteThrowIfUnresolved(SourceWriter writer, in KernelHostModel kernel, string? regions) =>
        writer.AppendLineIf(regions is not null,
            $"{regions}.ThrowIfUnresolved({SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true)});");

    // object? __gsharp_original_<k> = <name>;   for each T[] argument the CPU launcher replaces with a copy
    /// <summary>
    /// Keeps, before the CPU launcher replaces an <c>[In]</c> <c>T[]</c> argument with a copy for the kernel, the
    /// caller's array, which <see cref="WriteCpuArgumentRecords"/> records for the copy.
    /// </summary>
    public static void WriteCpuOriginals(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan sharing)
    {
        if (!UsesHostArrays(kernel))
        {
            return;
        }

        foreach (var shape in kernel.Parameters)
        {
            writer.AppendLineIf(IsCopied(sharing, shape),
                $"object? {KernelHostNames.GetLocal(LauncherLocal.OriginalArray, shape)} = {shape.Identifier};");
        }
    }

    private static bool IsCopied(in ArraySharingPlan sharing, in KernelParameterShape shape) =>
        shape.IsArray && shape.Container == ArrayContainerKind.Array && sharing.NeedsKernelCopy(shape.Ordinal);

    /// <summary>
    /// What the CPU launcher of <paramref name="kernel"/> passes as the launch's arrays to the <c>Unmarshal_</c>
    /// overloads that resolve them: its <c>HostArrayRegions</c>, or <c>null</c> without one; <see langword="null"/>
    /// when the kernel's caller cannot see an array it assigned, whose launcher calls the other overloads
    /// (<see cref="HeldArrayGate"/>).
    /// </summary>
    public static string? CpuRegions(in KernelHostModel kernel) =>
        !kernel.ResolvesHeldArrays ? null : UsesHostArrays(kernel) ? HostArrays : "null";

    /// <summary>
    /// The arguments after <c>native</c> of a launcher's <c>Unmarshal_</c> call: <c>&lt;regions&gt;, hStream</c>, or
    /// <c>hStream</c> for the overload that resolves nothing when <paramref name="regions"/> is <see langword="null"/>.
    /// </summary>
    public static string UnmarshalTail(string? regions) => regions is null ? "hStream" : $"{regions}, hStream";

    /// <summary>
    /// The launcher's <c>ILaunchArrayRegions</c> that holds the arrays the struct arguments of <paramref name="kernel"/>
    /// hold: the CUDA <c>DeviceArrayRegions</c> or the CPU <c>HostArrayRegions</c>; <see langword="null"/> when no
    /// argument holds arrays.
    /// </summary>
    public static string? Regions(in KernelHostModel kernel, bool isCuda)
    {
        if (!isCuda)
        {
            return UsesHostArrays(kernel) ? HostArrays : null;
        }

        return ArraySharingPlan.ForCuda(kernel, isDevicePtr: false).UsesTable && kernel.ResolvesHeldArrays
            ? GSharpInternalNames.Launcher.DeviceArrays
            : null;
    }

    // HostArrayRegions __gsharp_host_arrays = new();
    /// <summary>Declares the CPU launcher's <c>HostArrayRegions</c> when it keeps one (<see cref="UsesHostArrays"/>).</summary>
    public static void WriteCpuDeclaration(SourceWriter writer, in KernelHostModel kernel) =>
        writer.AppendLineIf(UsesHostArrays(kernel), $"{HostTypeNames.HostArrayRegions} {HostArrays} = new();");

    /// <summary>
    /// CPU: whether the shadow of the converted <c>T[]</c> parameter is rented and recorded before any element or struct
    /// is marshaled (<see cref="WriteCpuEarlyRecord"/>): an array of the launch that copies its elements in, beside
    /// another parameter that may hold arrays (a converted struct, or a converted array whose elements hold arrays),
    /// whose shadow sources (<see cref="ArraySharingPlan.IsShadowSource"/>) are rented early as well.
    /// </summary>
    public static bool IsCpuRecordedEarly(in KernelHostModel kernel, in ArraySharingPlan sharing, int index)
    {
        if (!CanRecordEarly(kernel, sharing, index))
        {
            return false;
        }

        for (var k = 0; k < sharing.Parameters.Length; k++)
        {
            if (sharing.IsShadowSource(index, k) && !CanRecordEarly(kernel, sharing, k))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanRecordEarly(in KernelHostModel kernel, in ArraySharingPlan sharing, int index) =>
        UsesHostArrays(kernel) &&
        sharing.Parameters[index] is { IsCpuConvertedArray: true, Container: ArrayContainerKind.Array } &&
        sharing.CopiesIn(index) &&
        !sharing.IsMarshaledLast(index) &&
        kernel.Parameters
            .AsStackEnumerable()
            .Any(index, static (shape, self) => shape.Ordinal != self && HoldsArrays(shape));

    // A parameter whose Marshal_ may meet an array of the launch in a field: a converted struct (a Nullable of one
    // included), or a converted array whose elements hold arrays
    private static bool HoldsArrays(in KernelParameterShape shape) =>
        shape.IsCpuConvertedStruct || shape is { IsCpuConvertedArray: true, Cpu.ConvertedElementHasArrayFields: true };

    // if (<name> is not null)
    // { GCHandle __gsharp_handle = GCHandle.Alloc(__gsharp_shadow_<ord>, GCHandleType.Pinned);
    //   __gsharp_host_arrays.Add(GCHandle.ToIntPtr(__gsharp_handle));
    //   __gsharp_host_arrays.Record(<name>, __gsharp_handle.AddrOfPinnedObject()); }
    /// <summary>
    /// CPU: pins the shadow of a converted <c>T[]</c> argument and records it before any struct or element is
    /// marshaled, so that a field holding the same array (of a struct, a <c>Nullable</c> value or an element of another
    /// array) takes this shadow (its <c>Marshal_</c> looks it up) instead of converting a second one: the kernel's
    /// writes through the field and through the argument then reach one shadow, which the first copy back that claims
    /// the array reads.
    /// </summary>
    public static void WriteCpuEarlyRecord(SourceWriter writer, in KernelParameterShape shape, in ArraySharingPlan sharing)
    {
        const string Handle = GSharpInternalNames.Launcher.PinnedHandle;
        var array = IsCopied(sharing, shape)
            ? KernelHostNames.GetLocal(LauncherLocal.OriginalArray, shape)
            : shape.ValueExpression;
        writer.AppendLine($"if ({array} is not null)");
        using (writer.Scope())
        {
            writer.AppendLine(
                $"{HostTypeNames.GCHandle} {Handle} = {HostTypeNames.GCHandle}.Alloc({KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)}, {HostTypeNames.GCHandleType}.Pinned);");
            writer.AppendLine($"{HostArrays}.Add({HostTypeNames.GCHandle}.ToIntPtr({Handle}));");
            writer.AppendLine($"{HostArrays}.Record({array}, {Handle}.AddrOfPinnedObject());");
        }
    }

    // __gsharp_host_arrays.Record(<name>, <the data address the native call passed>);   for each T[] argument
    // [WHY] Inside the fixed statements, right after the call: the address the kernel saw is the pinned one, which a
    // later lookup could not compute again once the array is unpinned
    /// <summary>Records each <c>T[]</c> argument of a CPU launch in its <c>HostArrayRegions</c>.</summary>
    /// <remarks>
    /// An argument the launcher replaced with a copy for the kernel (<c>[In]</c>) is recorded under the caller's array
    /// (<see cref="WriteCpuOriginals"/>), which is the array C# assigns and the CUDA table holds.
    /// </remarks>
    public static void WriteCpuArgumentRecords(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments, in ArraySharingPlan sharing)
    {
        if (!UsesHostArrays(kernel))
        {
            return;
        }

        foreach (var shape in kernel.Parameters)
        {
            if (!shape.IsArray || shape.Container != ArrayContainerKind.Array)
            {
                continue;
            }

            var array = IsCopied(sharing, shape)
                ? KernelHostNames.GetLocal(LauncherLocal.OriginalArray, shape)
                : shape.ValueExpression;
            writer.Append($"{HostArrays}.Record({array}, ");
            CpuNativeCallEmitter.WriteArrayProxyData(writer, shape, arguments.Arguments[shape.Ordinal].Group);
            writer.AppendLine(");");
        }
    }
}
