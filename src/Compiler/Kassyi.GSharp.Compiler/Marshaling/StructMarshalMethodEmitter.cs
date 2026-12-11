
namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>Emits Marshal_ methods that convert C# structs into native device representations.</summary>
internal static class StructMarshalMethodEmitter
{
    // With resolves, the CPU method records the arrays it pins in the launch's HostArrayRegions and gives two fields that
    // hold one array of converted elements one shadow (HeldArrayGate); a launch that passes a plain list gets neither
    internal static void WriteMarshalMethod(SourceWriter writer, INamedTypeSymbol s, StructLayoutInfo structLayout,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly, bool resolves)
    {
        var hasMirror = NativeStructEmitter.NeedsHostMirror(s, structLayout, launcherAssembly);
        writer.Append("public static unsafe void ");
        writer.AppendMarshalMethodName(s);
        using (writer.Parentheses())
        {
            writer.Append("ref ");
            writer.AppendFullyQualifiedCsharpName(s);
            writer.Append(hasMirror ? $" {StructMarshalingEmitter.MirroredHostParameter}, ref " : " host, ref ");
            writer.AppendAotStructPath(s);
            // CUDA records one device region per host array (DeviceArrayRegions, #707); the CPU records GCHandles
            writer.Append(" native, ");
            writer.Append(dialect.IsCuda
                ? $"{StructMarshalingEmitter.DeviceArrayRegionsType}? {StructMarshalingEmitter.CudaArraysParameter}"
                : $"{HostTypeNames.PointerList}? {StructMarshalingEmitter.CpuArraysParameter}");
            writer.Append($", {HostTypeNames.IntPtr} hStream = default");
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            if (structLayout.Transfer == TransferClass.Identical)
            {
                writer.Append($"native = {HostTypeNames.Unsafe}.As<");
                writer.AppendFullyQualifiedCsharpName(s);
                writer.Append(", ");
                writer.AppendAotStructPath(s);
                writer.AppendLine(">(ref host);");
            }
            else
            {
                // [WHY] The native value may be a reused ArrayPool shadow: a member that is not written (a null array
                // field) must read as empty, not as a device pointer that an earlier launch freed
                writer.AppendLine("native = default;");
                StructBlockCopyEmitter.WriteHostMirrorBinding(writer, s, hasMirror);
                foreach (var field in structLayout.DeviceFields)
                {
                    if (field.IsCopied)
                    {
                        WriteMarshalMember(writer, field.Member, dialect, resolves);
                    }
                }
            }
        }

        writer.AppendLine();
    }

    // public static void CopyArrays_<key>(ref <S> host)
    // { <host mirror binding>; if (host.<array> != null) { host.<array> = (<array type>)host.<array>.Clone();
    //   for (...) CopyArrays_<E>(ref host.<array>[i]); } CopyArrays_<nested>(ref host.<struct>);
    //   for (int k = 0; k < <N>; k++) { <the same for host[k]> } }

    private static void WriteMarshalMember(SourceWriter writer, StructAbiMember member, ITranspilerDialect dialect,
        bool resolves)
    {
        // GSH0078 reports the member; the shadow struct leaves it out
        if (NativeStructEmitter.IsOmittedFromShadow(member))
        {
            return;
        }

        var kind = NativeStructEmitter.ClassifyField(member, dialect);
        switch (kind)
        {
            case NativeFieldKind.FixedBuffer:
                StructBlockCopyEmitter.WriteBlockCopy(writer, member, toNative: true, dialect, resolves);
                break;
            case NativeFieldKind.ArrayProxy:
                WriteMarshalArrayProxy(writer, member, dialect, resolves);
                break;
            case NativeFieldKind.UserStruct:
                WriteMarshalUserStruct(writer, member, dialect);
                break;
            case NativeFieldKind.DirectValue:
                StructBlockCopyEmitter.WriteDirectCopy(writer, member, toNative: true);
                break;
            case NativeFieldKind.FixedBytesFallback:
                StructBlockCopyEmitter.WriteFixedBytesCopy(writer, member, toNative: true);
                break;
            default:
                throw new InvalidOperationException(
                    $"The native field kind {kind} of '{member.Name}' has no marshal code.");
        }
    }

    private static void WriteMarshalArrayProxy(SourceWriter writer, StructAbiMember member, ITranspilerDialect dialect,
        bool resolves)
    {
        var name = member.Name.ToCSharpIdentifier();
        WriteMarshalArrayLikeMember(writer, $"host.{name}", $"native.{name}", member.Type, dialect, resolves);
    }

    private static void WriteMarshalUserStruct(SourceWriter writer, StructAbiMember member, ITranspilerDialect dialect)
    {
        var name = member.Name.ToCSharpIdentifier();
        var arrays = StructArrayHelperEmitter.ArraysParameter(dialect);
        writer.AppendMarshalMethodName(member.Type);
        using (writer.Parentheses())
        {
            writer.Append($"ref host.{name}, ref native.{name}, {arrays}, hStream");
        }

        writer.AppendLine(";");
    }

    private const string ArrayProxy = "global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy";

    // An array field, or the view of another array-like field (Memory<T>, ArraySegment<T>, ..., #1267)
    internal static void WriteMarshalArrayLikeMember(SourceWriter writer, string host, string native,
        ITypeSymbol arrayLikeType, ITranspilerDialect dialect, bool resolves)
    {
        if (arrayLikeType is not IArrayTypeSymbol { ElementType: var elementType })
        {
            var view = ArrayFieldView.Create(arrayLikeType, dialect);
            ArrayViewFieldEmitter.WriteMarshal(writer, view, host, native, dialect);
            return;
        }

        if (!dialect.IsCuda)
        {
            WriteCpuMarshalArrayMember(writer, host, native, elementType, dialect, resolves);
            return;
        }

        writer.AppendLine($"if ({host} != null)");
        using (writer.Scope())
        {
            StructBlockCopyEmitter.WriteArrayElementSize(writer, host, elementType);

            writer.AppendLine("if (size > 0)");
            using (writer.Scope())
            {
                WriteSharedRegionLookup(writer, host, native);
                writer.AppendLine("else");
                using (writer.Scope())
                {
                    WriteDeviceArrayCopy(writer, host, native, elementType);
                }
            }

            // [WHY] An empty array is not null (#706): cuMemAlloc rejects zero bytes, so it gets a non-null address
            // that is never dereferenced, as Rust's NonNull::dangling() for an empty slice. It is not an allocation,
            // so it never enters the table of the launch (which frees what it holds); Unmarshal_ copies nothing back
            // for it (size 0)
            writer.AppendLine("else");
            using (writer.Scope())
            {
                writer.AppendLine($"{native}.Data = {ArrayProxy}.EmptyArrayData;");
            }

            writer.AppendLine($"{native}.Length = {host}.Length;");
        }
    }

    // if (deviceArrays != null && deviceArrays.TryGetRegion(<host>, out IntPtr region)) { <native>.Data = region; }
    // [WHY] In C# two fields that hold one array are one object, so the device must see one region too (#707): an array
    // that this launch already copied, through any field of any struct argument, gets that region and is not copied
    // again. Unmarshal_ then copies the same region back once per field, which writes the same bytes.
    private static void WriteSharedRegionLookup(SourceWriter writer, string host, string native)
    {
        const string Regions = StructMarshalingEmitter.CudaArraysParameter;
        writer.AppendLine(
            $"if ({Regions} != null && {Regions}.TryGetRegion({host}, out {HostTypeNames.IntPtr} region))");
        using (writer.Scope())
        {
            writer.AppendLine($"{native}.Data = region;");
        }
    }

    // cuMemAllocAsync(out <native>.Data, size); deviceArrays?.Add(<host>, <native>.Data); <copy the elements>
    // The region is recorded before the elements are marshaled, so an element that holds the same array finds it
    private static void WriteDeviceArrayCopy(SourceWriter writer, string host, string native, ITypeSymbol elementType)
    {
        writer.AppendLine(
            $"{HostTypeNames.CudaException}.ThrowIfError({HostTypeNames.CudaDriverApi}.cuMemAllocAsync(" +
            $"out {native}.Data, (global::System.IntPtr)size, hStream));");
        writer.AppendLine($"{StructMarshalingEmitter.CudaArraysParameter}?.Add({host}, {native}.Data);");

        if (!HostShadowStructs.UsesShadow(elementType, HostDialects.Cuda))
        {
            StructBlockCopyEmitter.WritePinnedCopy(writer, host, $"{native}.Data", toDevice: true);
            return;
        }

        WriteShadowArray(writer, "tempArray", host, elementType);

        writer.AppendLine($"for (int i = 0; i < {host}.Length; i++)");
        using (writer.Scope())
        {
            writer.AppendMarshalMethodName(elementType);
            writer.AppendLine(
                $"(ref {host}[i], ref tempArray[i], {StructMarshalingEmitter.CudaArraysParameter}, hStream);");
        }

        StructBlockCopyEmitter.WritePinnedCopy(writer, "tempArray", $"{native}.Data", toDevice: true);
    }


    // <element shadow>[] <local> = new <element shadow>[<host>.Length];
    internal static void WriteShadowArray(SourceWriter writer, string local, string host, ITypeSymbol elementType)
    {
        writer.AppendAotStructPath(elementType);
        writer.Append($"[] {local} = new ");
        writer.AppendAotStructPath(elementType);
        writer.AppendLine($"[{host}.Length];");
    }

    // [WHY] The CPU kernel runs in this process, so an array field is pinned and passed as it is, with no copy: the
    // kernel writes the host array itself, and two fields that hold one array see one array, as in C# (design L5). An
    // element that lays out differently goes through a pinned shadow array. The launcher frees every handle in its
    // finally block; a missing list would leak the pins, so it throws before pinning anything.
    private static void WriteCpuMarshalArrayMember(SourceWriter writer, string host, string native,
        ITypeSymbol elementType, ITranspilerDialect dialect, bool resolves)
    {
        const string GcHandle = HostTypeNames.GCHandle;
        const string Handles = StructMarshalingEmitter.CpuArraysParameter;
        var sharesShadow = resolves && KernelParameterShape.IsConverted(elementType, dialect);
        // The lookup's pattern variables stay in a block of the field's own
        using var fieldScope = sharesShadow ? writer.Scope() : default;
        if (sharesShadow)
        {
            WriteSharedShadowLookup(writer, host, native);
        }

        writer.AppendLine(sharesShadow ? $"else if ({host} != null)" : $"if ({host} != null)");
        using (writer.Scope())
        {
            writer.Append($"{HostTypeNames.PointerList} pinnedHandles = {Handles} ?? ");
            writer.AppendLine($"throw new {HostTypeNames.ArgumentNullException}(\"{Handles}\");");
            var pinned = host;
            if (KernelParameterShape.IsConverted(elementType, dialect))
            {
                WriteShadowArray(writer, "shadow", host, elementType);
                writer.AppendLine($"for (int i = 0; i < {host}.Length; i++)");
                using (writer.Scope())
                {
                    writer.AppendMarshalMethodName(elementType);
                    writer.AppendLine($"(ref {host}[i], ref shadow[i], {StructMarshalingEmitter.CpuArraysParameter}, hStream);");
                }

                pinned = "shadow";
            }

            writer.AppendLine(
                $"{GcHandle} handle = {GcHandle}.Alloc({pinned}, {HostTypeNames.GCHandleType}.Pinned);");
            writer.AppendLine($"pinnedHandles.Add({GcHandle}.ToIntPtr(handle));");
            writer.AppendLine($"{native}.Data = handle.AddrOfPinnedObject();");
            // [WHY] A launch that resolves the arrays a kernel assigns (HostArrayRegions) records each one with the
            // address the kernel sees, the shadow's for converted elements
            writer.AppendLineIf(resolves,
                $"({Handles} as {HostTypeNames.HostArrayRegions})?.Record({host}, {native}.Data);");
            writer.AppendLine($"{native}.Length = {host}.Length;");
        }
    }

    // if (<host> != null && allocatedPtrs is HostArrayRegions regions && regions.TryGetData(<host>, IntPtr.Zero, out IntPtr shared))
    // { <native>.Data = shared; <native>.Length = <host>.Length; }
    // [WHY] Two fields that hold one array of converted elements are one array in C#, so the kernel must see one shadow
    // for both, as CUDA gives them one region: the first field's shadow, which the launch's HostArrayRegions recorded
    private static void WriteSharedShadowLookup(SourceWriter writer, string host, string native)
    {
        const string Handles = StructMarshalingEmitter.CpuArraysParameter;
        writer.AppendLine(
            $"if ({host} != null && {Handles} is {HostTypeNames.HostArrayRegions} regions && " +
            $"regions.TryGetData({host}, {HostTypeNames.IntPtr}.Zero, out {HostTypeNames.IntPtr} shared))");
        using (writer.Scope())
        {
            writer.AppendLine($"{native}.Data = shared;");
            writer.AppendLine($"{native}.Length = {host}.Length;");
        }
    }

    // The kernel wrote the pinned host array itself, so only a shadow array of converted elements is copied back:
    // if (<host> != null && <native>.Data != IntPtr.Zero)
    // { <element shadow>* shadow = (<element shadow>*)<native>.Data;
    // for (...) Unmarshal_<element>(ref <host>[i], ref shadow[i], hStream); }
    // The shadow stays pinned until the launcher's finally block, after the unmarshaling.
}
