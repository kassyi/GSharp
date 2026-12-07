
namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>Emits Unmarshal_ methods that convert native device representations back into C# structs.</summary>
internal static class StructUnmarshalMethodEmitter
{
    // With resolves, the overload that takes the launch's arrays and resolves the arrays the kernel assigned to the
    // struct's fields (HeldArrayGate); the other one copies the elements back and assigns only a null array, and the
    // launch of a kernel whose caller cannot see such an assignment calls it
    internal static void WriteUnmarshalMethod(SourceWriter writer, INamedTypeSymbol s, StructLayoutInfo structLayout,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly, bool resolves)
    {
        var hasMirror = NativeStructEmitter.NeedsHostMirror(s, structLayout, launcherAssembly);
        writer.Append("public static unsafe void ");
        writer.AppendUnmarshalMethodName(s);
        using (writer.Parentheses())
        {
            writer.Append("ref ");
            writer.AppendFullyQualifiedCsharpName(s);
            writer.Append(hasMirror ? $" {StructMarshalingEmitter.MirroredHostParameter}, ref " : " host, ref ");
            writer.AppendAotStructPath(s);
            WriteLaunchArraysAndStream(writer, resolves);
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            if (structLayout.Transfer == TransferClass.Identical)
            {
                writer.Append($"host = {HostTypeNames.Unsafe}.As<");
                writer.AppendAotStructPath(s);
                writer.Append(", ");
                writer.AppendFullyQualifiedCsharpName(s);
                writer.AppendLine(">(ref native);");
            }
            else
            {
                StructBlockCopyEmitter.WriteHostMirrorBinding(writer, s, hasMirror);
                foreach (var field in structLayout.DeviceFields)
                {
                    if (field.IsCopied)
                    {
                        WriteUnmarshalMember(writer, field.Member, dialect, resolves);
                    }
                }
            }
        }

        writer.AppendLine();
    }

    /// <summary>
    /// Emits <c>UnmarshalArrays_{key}</c>, which copies device writes back into the elements of arrays and writable
    /// array views held by an <c>in</c> struct parameter without modifying any field of the struct itself.
    /// </summary>
    /// <remarks>
    /// With <paramref name="resolves"/>, the overload that takes the launch's arrays (<see cref="WriteUnmarshalMethod"/>):
    /// it copies the elements back from the address each array had before the launch, which a struct by value needs
    /// too, and resolves the fields of the elements, which the caller shares.
    /// </remarks>
    internal static void WriteUnmarshalArraysMethod(SourceWriter writer, INamedTypeSymbol s,
        StructLayoutInfo structLayout, ITranspilerDialect dialect, IAssemblySymbol launcherAssembly, bool resolves)
    {
        if (!HostShadowStructs.HoldsArrayFields(s))
        {
            return;
        }

        var hasMirror = NativeStructEmitter.NeedsHostMirror(s, structLayout, launcherAssembly);
        writer.Append("public static unsafe void ");
        writer.AppendUnmarshalArraysMethodName(s);
        using (writer.Parentheses())
        {
            writer.Append("in ");
            writer.AppendFullyQualifiedCsharpName(s);
            writer.Append(hasMirror ? $" {StructMarshalingEmitter.MirroredHostParameter}, ref " : " host, ref ");
            writer.AppendAotStructPath(s);
            WriteLaunchArraysAndStream(writer, resolves);
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            StructBlockCopyEmitter.WriteHostMirrorBinding(writer, s, hasMirror, readOnly: true);
            foreach (var field in structLayout.DeviceFields)
            {
                if (field.IsCopied)
                {
                    WriteUnmarshalArraysMember(writer, field.Member, dialect, resolves);
                }
            }
        }

        writer.AppendLine();
    }

    // " native, ILaunchArrayRegions? launchArrays, IntPtr hStream = default", or " native, IntPtr hStream = default"
    private static void WriteLaunchArraysAndStream(SourceWriter writer, bool resolves) =>
        writer.Append(resolves
            ? $" native, {HostTypeNames.LaunchArrayRegions}? {LaunchArrays}, {HostTypeNames.IntPtr} hStream = default"
            : " native, global::System.IntPtr hStream = default");

    private const string LaunchArrays = StructMarshalingEmitter.LaunchArraysParameter;

    private static void WriteUnmarshalArraysMember(SourceWriter writer, StructAbiMember member,
        ITranspilerDialect dialect, bool resolves)
    {
        if (NativeStructEmitter.IsOmittedFromShadow(member))
        {
            return;
        }

        var kind = NativeStructEmitter.ClassifyField(member, dialect);
        switch (kind)
        {
            case NativeFieldKind.ArrayProxy:
                var proxyName = member.Name.ToCSharpIdentifier();
                WriteUnmarshalArrayLikeMember(writer, $"host.{proxyName}", $"native.{proxyName}", member.Type, dialect,
                    field: null, resolves);
                break;
            case NativeFieldKind.UserStruct when HostShadowStructs.HoldsArrayFields(member.Type) ||
                                                 member.Type.IsNullableArrayLike():
                var structName = member.Name.ToCSharpIdentifier();
                writer.AppendUnmarshalArraysMethodName(member.Type);
                using (writer.Parentheses())
                {
                    writer.Append($"in host.{structName}, ref native.{structName}, {StructMarshalingEmitter.UnmarshalTail(resolves)}");
                }

                writer.AppendLine(";");
                break;
            case NativeFieldKind.FixedBuffer when member.Kind == StructAbiMemberKind.InlineArrayElement &&
                                                 (member.Type.IsArrayLikeType() ||
                                                  HostShadowStructs.HoldsArrayFields(member.Type)):
                WriteInlineArrayUnmarshalArrays(writer, member, dialect, resolves);
                break;
        }
    }

    private static void WriteInlineArrayUnmarshalArrays(SourceWriter writer, StructAbiMember member,
        ITranspilerDialect dialect, bool resolves)
    {
        var name = member.Name.ToCSharpIdentifier();
        writer.AppendLine($"fixed (byte* pField = native.{name})");
        using (writer.Scope())
        {
            writer.AppendLine($"for (int k = 0; k < {member.ElementCount}; k++)");
            using (writer.Scope())
            {
                if (member.Type.IsArrayLikeType())
                {
                    WriteUnmarshalArrayLikeMember(writer, "host[k]",
                        "((global::Kassyi.GSharp.Runtime.Interop.GSharpArrayProxy*)pField)[k]", member.Type, dialect,
                        field: null, resolves);
                    return;
                }

                var shadow = AotHostNames.GetAotStructPath(member.Type);
                writer.AppendUnmarshalArraysMethodName(member.Type);
                writer.AppendLine($"(in host[k], ref (({shadow}*)pField)[k], {StructMarshalingEmitter.UnmarshalTail(resolves)});");
            }
        }
    }


    private static void WriteUnmarshalMember(SourceWriter writer, StructAbiMember member, ITranspilerDialect dialect,
        bool resolves)
    {
        if (NativeStructEmitter.IsOmittedFromShadow(member))
        {
            return;
        }

        var kind = NativeStructEmitter.ClassifyField(member, dialect);
        switch (kind)
        {
            case NativeFieldKind.FixedBuffer:
                StructBlockCopyEmitter.WriteBlockCopy(writer, member, toNative: false, dialect, resolves);
                break;
            case NativeFieldKind.ArrayProxy:
                WriteUnmarshalArrayProxy(writer, member, dialect, resolves);
                break;
            case NativeFieldKind.UserStruct:
                WriteUnmarshalUserStruct(writer, member, resolves);
                break;
            case NativeFieldKind.DirectValue:
                StructBlockCopyEmitter.WriteDirectCopy(writer, member, toNative: false);
                break;
            case NativeFieldKind.FixedBytesFallback:
                StructBlockCopyEmitter.WriteFixedBytesCopy(writer, member, toNative: false);
                break;
            default:
                throw new InvalidOperationException(
                    $"The native field kind {kind} of '{member.Name}' has no unmarshal code.");
        }
    }

    private static void WriteUnmarshalArrayProxy(SourceWriter writer, StructAbiMember member,
        ITranspilerDialect dialect, bool resolves)
    {
        var name = member.Name.ToCSharpIdentifier();
        WriteUnmarshalArrayLikeMember(writer, $"host.{name}", $"native.{name}", member.Type, dialect,
            FieldLabel(member), resolves);
    }

    /// <summary>The field as the user wrote it, which a report of an array the kernel assigned to it names (<c>Holder.Items</c>).</summary>
    internal static string FieldLabel(in StructAbiMember member) =>
        member.Symbol.ContainingType.Name + "." + member.Name;

    private static void WriteUnmarshalUserStruct(SourceWriter writer, StructAbiMember member, bool resolves)
    {
        var name = member.Name.ToCSharpIdentifier();
        writer.AppendUnmarshalMethodName(member.Type);
        using (writer.Parentheses())
        {
            writer.Append($"ref host.{name}, ref native.{name}, {StructMarshalingEmitter.UnmarshalTail(resolves)}");
        }

        writer.AppendLine(";");
    }

    // An array field, or the view of another array-like field (Memory<T>, ArraySegment<T>, ..., #1267). A T[] field
    // with a field label is one the kernel may assign (an Unmarshal_ writes it back); without one (UnmarshalArrays_ of
    // an in struct, whose fields the kernel cannot assign, or of a struct by value, whose fields C# discards) only the
    // elements go back. With resolves, the elements go back from the address the array had before the launch and an
    // assigned array is resolved against the launch's arrays (WriteAssignedArray); without, the elements go back from
    // the field's address after the launch and only a null array is assigned (WriteMainArrayMember).
    internal static void WriteUnmarshalArrayLikeMember(SourceWriter writer, string host, string native,
        ITypeSymbol arrayLikeType, ITranspilerDialect dialect, string? field, bool resolves)
    {
        if (arrayLikeType is not IArrayTypeSymbol { ElementType: var elementType })
        {
            ArrayViewFieldEmitter.WriteUnmarshal(writer, ArrayFieldView.Create(arrayLikeType, dialect), host, native,
                dialect, resolves);
            return;
        }

        if (!resolves)
        {
            WriteMainArrayMember(writer, host, native, elementType, dialect, assignNullArray: field is not null);
            return;
        }

        // The CPU kernel wrote the pinned host array itself: only converted elements come back, from a shadow
        if (!dialect.IsCuda && !KernelParameterShape.IsConverted(elementType, dialect))
        {
            if (field is not null)
            {
                WriteAssignedArray(writer, host, native, elementType, dialect, field, before: null);
            }

            return;
        }

        using (writer.Scope())
        {
            writer.AppendLine(
                $"{HostTypeNames.IntPtr} before = {HostTypeNames.HeldArrayResolution}.DataBefore({LaunchArrays}, {host}, {native});");
            // [WHY] Claimed once per array: another holder copies the same region back otherwise, and a second walk of
            // one converted array would copy into arrays its elements took from the first walk
            var claim = $" && {HostTypeNames.HeldArrayResolution}.ClaimCopyBack({LaunchArrays}, {host})";
            WriteElementsBack(writer, host, "before", $"before != {HostTypeNames.IntPtr}.Zero && ", elementType,
                dialect, claim);
            if (field is not null)
            {
                WriteAssignedArray(writer, host, native, elementType, dialect, field, "before");
            }
        }
    }

    // if (<native>.Data == IntPtr.Zero) <host> = default;
    // else if (HeldArrayResolution.IsReassigned(<before, or launchArrays>, <host>, <native>))
    //   <host> = HeldArrayResolution.Resolve<E>(launchArrays, <native>, sizeof(<E as the kernel reads it>), <host>, "<S>.<F>");
    // [WHY] The kernel may assign another array to the field, as C# lets it (a ref struct, an element of an array of
    // structs). The device cannot create an array, so the value is null (#1841: a null array has no address) or one of
    // the launch's arrays, which the launch recorded before it ran; the elements of every array went back to the array
    // that held them before the launch (WriteElementsBack), so assigning the found array is all that is left. The
    // address before the launch is the one the elements went back from when they did; a CPU array read in place is
    // compared with its own address instead (HeldArrayResolution.IsReassigned).
    private static void WriteAssignedArray(SourceWriter writer, string host, string native, ITypeSymbol elementType,
        ITranspilerDialect dialect, string field, string? before)
    {
        writer.AppendLine($"if ({native}.Data == {HostTypeNames.IntPtr}.Zero) {host} = default;");
        writer.Append(
            $"else if ({HostTypeNames.HeldArrayResolution}.IsReassigned({before ?? LaunchArrays}, {host}, {native})) " +
            $"{host} = {HostTypeNames.HeldArrayResolution}.Resolve<");
        writer.AppendFullyQualifiedCsharpName(elementType);
        writer.Append($">({LaunchArrays}, {native}, sizeof(");
        WriteDeviceElementType(writer, elementType, dialect);
        writer.AppendLine($"), {host}, {SymbolDisplay.FormatLiteral(field, quote: true)});");
    }

    // The element as the kernel's memory holds it: the shadow struct of a converted element
    private static void WriteDeviceElementType(SourceWriter writer, ITypeSymbol elementType,
        ITranspilerDialect dialect)
    {
        if (KernelParameterShape.IsConverted(elementType, dialect))
        {
            writer.AppendAotStructPath(elementType);
            return;
        }

        writer.AppendFullyQualifiedCsharpName(elementType);
    }

    // Copies the elements the kernel wrote at <data> back into <host>, the array the field held before the launch
    // CUDA: if (<condition><host> != null) { int size = ...; if (size > 0) { <copy from data, element by element for a
    //       converted element> } }
    // CPU:  the kernel wrote the pinned host array itself; only the shadow of converted elements is read back:
    //       if (<condition><host> != null<claim>) { <shadow>* shadow = (<shadow>*)<data>; for (...) Unmarshal_<E>(...); }
    private static void WriteElementsBack(SourceWriter writer, string host, string data, string condition,
        ITypeSymbol elementType, ITranspilerDialect dialect, string claim = "")
    {
        if (!dialect.IsCuda)
        {
            if (!KernelParameterShape.IsConverted(elementType, dialect))
            {
                return;
            }

            writer.AppendLine($"if ({condition}{host} != null{claim})");
            using (writer.Scope())
            {
                writer.AppendAotStructPath(elementType);
                writer.Append("* shadow = (");
                writer.AppendAotStructPath(elementType);
                writer.AppendLine($"*){data};");
                writer.AppendLine($"for (int i = 0; i < {host}.Length; i++)");
                using (writer.Scope())
                {
                    writer.AppendUnmarshalMethodName(elementType);
                    writer.AppendLine($"(ref {host}[i], ref shadow[i], {LaunchArrays}, hStream);");
                }
            }

            return;
        }

        writer.AppendLine($"if ({condition}{host} != null{claim})");
        using (writer.Scope())
        {
            StructBlockCopyEmitter.WriteArrayElementSize(writer, host, elementType);

            writer.AppendLine("if (size > 0)");
            using (writer.Scope())
            {
                if (HostShadowStructs.UsesShadow(elementType, HostDialects.Cuda))
                {
                    StructMarshalMethodEmitter.WriteShadowArray(writer, "tempArray", host, elementType);

                    StructBlockCopyEmitter.WritePinnedCopy(writer, "tempArray", data, toDevice: false);

                    writer.AppendLine($"for (int i = 0; i < {host}.Length; i++)");
                    using (writer.Scope())
                    {
                        writer.AppendUnmarshalMethodName(elementType);
                        writer.AppendLine($"(ref {host}[i], ref tempArray[i], {LaunchArrays}, hStream);");
                    }
                }
                else
                {
                    StructBlockCopyEmitter.WritePinnedCopy(writer, host, data, toDevice: false);
                }
            }
        }
    }

    // The launch of a kernel whose caller cannot see an array it assigned (HeldArrayGate)
    // CUDA: if (<native>.Data == IntPtr.Zero) { <host> = default; } else if (<host> != null) { <copy back> }
    //       (or if (<native>.Data != IntPtr.Zero && <host> != null) without assignNullArray)
    // CPU:  if (<native>.Data == IntPtr.Zero) { <host> = default; } [else if (<host> != null) { <shadow copy back> }]
    private static void WriteMainArrayMember(SourceWriter writer, string host, string native, ITypeSymbol elementType,
        ITranspilerDialect dialect, bool assignNullArray)
    {
        if (!dialect.IsCuda)
        {
            WriteCpuUnmarshalArrayMember(writer, host, native, elementType, dialect, assignNullArray);
            return;
        }

        if (assignNullArray)
        {
            WriteNullArrayAssigned(writer, host, native);
            writer.AppendLine($"else if ({host} != null)");
        }
        else
        {
            writer.AppendLine($"if ({native}.Data != global::System.IntPtr.Zero && {host} != null)");
        }

        using (writer.Scope())
        {
            StructBlockCopyEmitter.WriteArrayElementSize(writer, host, elementType);

            writer.AppendLine("if (size > 0)");
            using (writer.Scope())
            {
                if (HostShadowStructs.UsesShadow(elementType, HostDialects.Cuda))
                {
                    StructMarshalMethodEmitter.WriteShadowArray(writer, "tempArray", host, elementType);

                    StructBlockCopyEmitter.WritePinnedCopy(writer, "tempArray", $"{native}.Data", toDevice: false);

                    writer.AppendLine($"for (int i = 0; i < {host}.Length; i++)");
                    using (writer.Scope())
                    {
                        writer.AppendUnmarshalMethodName(elementType);
                        writer.AppendLine($"(ref {host}[i], ref tempArray[i], hStream);");
                    }
                }
                else
                {
                    StructBlockCopyEmitter.WritePinnedCopy(writer, host, $"{native}.Data", toDevice: false);
                }
            }
        }
    }

    // if (<native>.Data == IntPtr.Zero) <host> = default;
    // [WHY] The kernel assigned a null array to the field (a null array has no address). The marshaled arrays are
    // pinned or copied in place, so the host array keeps its elements, but the field itself must become what the
    // kernel wrote, as C# does (#1841). An array the launcher marshaled is never at address 0: an empty array gets
    // EmptyArrayData and a null host array stays null.
    private static void WriteNullArrayAssigned(SourceWriter writer, string host, string native)
    {
        writer.AppendLine($"if ({native}.Data == global::System.IntPtr.Zero)");
        using (writer.Scope())
        {
            writer.AppendLine($"{host} = default;");
        }
    }

    // The kernel wrote the pinned host array itself, so only a shadow array of converted elements is copied back
    private static void WriteCpuUnmarshalArrayMember(SourceWriter writer, string host, string native,
        ITypeSymbol elementType, ITranspilerDialect dialect, bool assignNullArray)
    {
        if (assignNullArray)
        {
            WriteNullArrayAssigned(writer, host, native);
        }

        if (!KernelParameterShape.IsConverted(elementType, dialect))
        {
            return;
        }

        writer.AppendLine(assignNullArray
            ? $"else if ({host} != null)"
            : $"if ({native}.Data != global::System.IntPtr.Zero && {host} != null)");
        using (writer.Scope())
        {
            writer.AppendAotStructPath(elementType);
            writer.Append("* shadow = (");
            writer.AppendAotStructPath(elementType);
            writer.AppendLine($"*){native}.Data;");
            writer.AppendLine($"for (int i = 0; i < {host}.Length; i++)");
            using (writer.Scope())
            {
                writer.AppendUnmarshalMethodName(elementType);
                writer.AppendLine($"(ref {host}[i], ref shadow[i], hStream);");
            }
        }
    }
}
