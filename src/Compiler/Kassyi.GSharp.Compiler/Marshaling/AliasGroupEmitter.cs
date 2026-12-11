namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Writes the comparison of a launch's arguments for overlapping memory (<see cref="LaunchAliasPlan"/>) and the
/// handling of the groups it finds: one device region per group on CUDA (#857, #1061), one copy for the
/// <c>[In]</c> members of a group on the CPU (#985). A launch without an overlap gets <see langword="null"/> from the
/// comparison and runs the launcher's code for each argument as before.
/// </summary>
internal static class AliasGroupEmitter
{
    private const string GroupsType = AliasRangeEmitter.GroupsType;
    private const string Aliases = AliasRangeEmitter.Aliases;
    private const string DeviceArrays = GSharpInternalNames.Launcher.DeviceArrays;
    private const string ImmutableCollectionsMarshalType =
        "global::System.Runtime.InteropServices.ImmutableCollectionsMarshal";
    private const string StagingType = "global::Kassyi.GSharp.Runtime.Interop.HostAliasStaging";
    private const string CopiesType = "global::Kassyi.GSharp.Runtime.Interop.HostAliasCopies";
    private const string Group = GSharpInternalNames.Launcher.AliasGroup;
    private const string Host = GSharpInternalNames.Launcher.AliasHost;
    private const string Native = GSharpInternalNames.Launcher.AliasNative;
    private const string Index = GSharpInternalNames.Launcher.AliasIndex;
    private const string Handles = GSharpInternalNames.Launcher.AliasHandles;
    private const string Held = GSharpInternalNames.Launcher.AliasHeld;

    // HostAliasGroups? __gsharp_aliases = null;
    /// <summary>Declares the groups of the launch, before the launcher's <c>try</c> block.</summary>
    public static void WriteDeclaration(SourceWriter writer, in LaunchAliasPlan plan)
    {
        writer.AppendLineIf(plan.IsActive && !plan.ChecksAlignmentOnly, $"{GroupsType}? {Aliases} = null;");
        writer.AppendLineIf(plan.HasHeldArrays, $"{StructArrayHelperEmitter.HeldArraysType}? {Held} = null;");
    }

    /// <summary>
    /// The condition that parameter <paramref name="parameterIndex"/> is a member of a group, or <see langword="null"/>
    /// when it never takes its copy from a group.
    /// </summary>
    public static string? MemberTest(in LaunchAliasPlan plan, int parameterIndex) =>
        plan.MemberIndexOf(parameterIndex) is var index and >= 0 ? $"{Aliases}?.IsMember({index}) == true" : null;

    // <pins> { __gsharp_aliases = HostAliasGroups.Find(...);
    //   if (__gsharp_aliases != null) { __gsharp_aliases.CopyToDevice(<ranges>, hStream); [<table>] } }
    /// <summary>
    /// CUDA: finds the groups, allocates and fills their device regions, and records the region of each <c>T[]</c>
    /// member in the launch's <c>DeviceArrayRegions</c>, so that a struct field that holds the same array takes it.
    /// </summary>
    public static void WriteCudaGroups(SourceWriter writer, in ArraySharingPlan sharing)
    {
        var plan = sharing.Aliases;
        if (!plan.IsActive)
        {
            return;
        }

        writer.AppendLine("// Find the arguments that overlap and give each group one device region");
        WriteHeldArrays(writer, sharing, isCuda: true);
        using (AliasRangeEmitter.WritePinnedRanges(writer, plan.Ranges))
        {
            AliasRangeEmitter.WriteFind(writer, plan.Ranges, plan.HasHeldArrays);
            WriteClearedOutArguments(writer, sharing);
            writer.AppendLine($"if ({Aliases} != null)");
            using (writer.Scope())
            {
                WriteCudaGroupRegions(writer, sharing);
            }
        }
    }

    // __gsharp_aliases.CopyToDevice(<ranges>, hStream); [__gsharp_alias_held.AddRegions(...);]
    // [if (__gsharp_aliases.IsMember(<k>)) __gsharp_device_arrays.AddShared(<array>, <region>);] <conversions>
    private static void WriteCudaGroupRegions(SourceWriter writer, in ArraySharingPlan sharing)
    {
        var plan = sharing.Aliases;
        var ranges = AliasRangeEmitter.RangesSpan(plan.Ranges, plan.HasHeldArrays);
        writer.AppendLine($"{Aliases}.CopyToDevice({ranges}, hStream);");
        var table = sharing.UsesTable ? DeviceArrays : "null";
        writer.AppendLineIf(plan.HasHeldArrays,
            $"{Held}.AddRegions({Aliases}, {plan.Ranges.Length}, {table});");
        for (var k = 0; k < plan.Candidates.Length && sharing.UsesTable; k++)
        {
            var shape = sharing.Parameters[plan.Candidates[k]];
            if (shape.IsSharableArray)
            {
                writer.AppendLine($"if ({Aliases}.IsMember({k})) " +
                    $"{DeviceArrays}.AddShared({shape.Identifier}, {Aliases}.GetDevicePointer({k}));");
            }
        }

        WriteConversions(writer, plan, toDevice: true, isCuda: true, resolves: false);
    }

    // if (__gsharp_aliases != null) { <pins> { __gsharp_aliases.CopyToHost(<ranges>, hStream); } }
    /// <summary>CUDA: copies the groups back after the launch, pinning the arguments again.</summary>
    /// <remarks>
    /// With <paramref name="resolves"/>, the elements' <c>Unmarshal_</c> resolves the arrays the kernel assigned against
    /// the launch's table (<see cref="HeldArrayGate"/>).
    /// </remarks>
    public static void WriteCudaCopyBack(SourceWriter writer, in ArraySharingPlan sharing, bool resolves)
    {
        var plan = sharing.Aliases;
        if (!plan.IsActive)
        {
            return;
        }

        writer.AppendLine($"if ({Aliases} != null)");
        using (writer.Scope())
        {
            using (AliasRangeEmitter.WritePinnedRanges(writer, plan.Ranges))
            {
                writer.AppendLine(
                    $"{Aliases}.CopyToHost({AliasRangeEmitter.RangesSpan(plan.Ranges, plan.HasHeldArrays)}, hStream);");
                WriteConversions(writer, plan, toDevice: false, isCuda: true, resolves);
            }
        }
    }

    /// <summary>CUDA: frees the regions of the groups, in the launcher's <c>finally</c> block.</summary>
    public static void WriteCudaFree(SourceWriter writer, in LaunchAliasPlan plan)
    {
        writer.AppendLineIf(plan.IsActive, $"{Aliases}?.FreeDevice(hStream);");
        writer.AppendLineIf(plan.HasHeldArrays, $"{Held}?.Free();");
    }

    // __gsharp_alias_held = new(); <the AliasHeldArrays_ call of each struct argument>; __gsharp_alias_held.Pin();
    // [WHY] The arrays that the struct arguments hold are pinned for the launch and take part in the comparison as
    // whole arrays, so that a slice of one of them joins its group (#1849)
    private static void WriteHeldArrays(SourceWriter writer, in ArraySharingPlan sharing, bool isCuda)
    {
        var plan = sharing.Aliases;
        if (!plan.HasHeldArrays)
        {
            return;
        }

        writer.AppendLine($"{Held} = new();");
        // [WHY] On CPU, struct field Marshal_ allocates a fresh shadow without HostAliasStaging lookup and
        // WriteCpuHeldRelease frees Held before WriteCpuConversions, so CPU keeps HeldConversionKey to reject
        // overlapping CPU-converted held elements explicitly rather than staging them with candidates
        if (isCuda)
        {
            foreach (var conversion in plan.Conversions)
            {
                writer.AppendLine(
                    $"{Held}.MapConversion(typeof({conversion.HostType}), {conversion.Key}, sizeof({conversion.ShadowType}));");
            }
        }

        // [WHY] A kernel that pins or takes the address of a struct argument can write the read-only views that it holds,
        // so they are compared as writable ones (HostAliasHeldArrays.ViewsMayBeWritten); the property is set for every
        // source once one needs it, so that the line of a source that does not escape resets it
        var anyEscapes = false;
        foreach (var index in plan.HeldSources)
        {
            anyEscapes |= sharing.Parameters[index].PointerEscapes;
        }

        foreach (var index in plan.HeldSources)
        {
            WriteHeldArraysOf(writer, sharing, index, isCuda, anyEscapes);
        }

        writer.AppendLine($"{Held}.Pin();");
    }

    // held.CopiesBack = <bool>; [held.ViewsMayBeWritten = <bool>;] <the AliasHeldArrays_ call of the argument, or of each of its elements>
    // [WHY] A read-only container is copied in only, so the arrays that its elements hold are not copied back; each
    // element is passed through Unsafe.AsRef, as the method takes a ref and the element is a ref readonly
    private static void WriteHeldArraysOf(SourceWriter writer, in ArraySharingPlan sharing, int index, bool isCuda,
        bool writesIfAnyEscapes)
    {
        var shape = sharing.Parameters[index];
        var method = shape.HeldArraysMethodName ?? throw new InvalidOperationException(
            $"Parameter '{shape.Identifier}' holds no arrays.");
        var copiesBack = isCuda
            ? !shape.IsArray || sharing.CopiesBack(index)
            : !(shape.IsArray && (sharing.NeedsKernelCopy(index) || shape.IsReadOnlyContainer));
        writer.AppendLine($"{Held}.CopiesBack = {(copiesBack ? "true" : "false")};");
        writer.AppendLineIf(writesIfAnyEscapes,
            $"{Held}.ViewsMayBeWritten = {(shape.PointerEscapes ? "true" : "false")};");
        if (!shape.IsArray)
        {
            writer.AppendLine($"{method}(ref {shape.ReferenceExpression}, {Held});");
            return;
        }

        var element = $"{shape.SpanExpression}[{Index}]";
        var reference = shape.IsReadOnlyContainer ? $"{HostTypeNames.Unsafe}.AsRef(in {element})" : element;
        writer.AppendLine($"for (int {Index} = 0; {Index} < {shape.SpanExpression}.Length; {Index}++)");
        using (writer.Scope())
        {
            writer.AppendLine($"{method}(ref {reference}, {Held});");
        }
    }

    // List<IntPtr>? __gsharp_alias_handles = null;   (CPU, before the try block that frees them)
    // [WHY] Created only with the groups (WriteCpuConversions), so that a launch without an overlap allocates nothing
    /// <summary>CPU: declares the list of the handles that the conversion of the groups pins.</summary>
    public static void WriteCpuHandlesDeclaration(SourceWriter writer, in LaunchAliasPlan plan) =>
        writer.AppendLineIf(plan.HasConversions, $"{HostTypeNames.PointerList}? {Handles} = null;");

    // if (__gsharp_alias_handles != null) foreach (IntPtr __gsharp_handle in ...) GCHandle.FromIntPtr(...).Free();
    // (none when the handles go into the launch's HostArrayRegions <host arrays>, which frees them once)
    /// <summary>CPU: frees the handles of <see cref="WriteCpuHandlesDeclaration"/>, in the finally block.</summary>
    public static void WriteCpuHandlesRelease(SourceWriter writer, in LaunchAliasPlan plan, string? hostArrays)
    {
        if (!plan.HasConversions || hostArrays is not null)
        {
            return;
        }

        const string Handle = GSharpInternalNames.Launcher.PinnedHandle;
        writer.Append($"if ({Handles} != null) foreach ({HostTypeNames.IntPtr} {Handle} in {Handles}) ");
        writer.AppendLine($"{HostTypeNames.GCHandle}.FromIntPtr({Handle}).Free();");
    }

    // if (__gsharp_aliases != null) { <pins> { <conversion of the converted groups> } }
    /// <summary>
    /// CPU: converts the groups of converted elements into their buffers before the native call
    /// (<paramref name="toDevice"/>), or back into the host elements after it, pinning the arguments again.
    /// </summary>
    /// <remarks>
    /// <paramref name="hostArrays"/> is, to the device, the launch's <c>HostArrayRegions</c>, or <see langword="null"/>
    /// without one: the group's <c>Marshal_</c> pins into it and records the arrays it pins. Back, it is the launch's
    /// arrays that its <c>Unmarshal_</c> resolves an array field the kernel assigned against, as for the other arguments
    /// (<see cref="HeldArrayWriteBack.CpuRegions"/>), or <see langword="null"/> for the overload that resolves nothing.
    /// </remarks>
    public static void WriteCpuConversions(SourceWriter writer, in LaunchAliasPlan plan, bool toDevice,
        string? hostArrays)
    {
        if (!plan.HasConversions)
        {
            return;
        }

        writer.AppendLine($"if ({Aliases} != null)");
        using (writer.Scope())
        {
            writer.AppendLineIf(toDevice, $"{Handles} = {hostArrays ?? "new()"};");
            using (AliasRangeEmitter.WritePinnedRanges(writer, plan.Ranges))
            {
                WriteConversions(writer, plan, toDevice, isCuda: false, resolves: hostArrays is not null, hostArrays);
            }
        }
    }

    // CPU: HostAliasStaging.GetBufferPointer(__gsharp_aliases, <k>), the member's address in its group's buffer
    /// <summary>
    /// CPU: the condition and the address that a converted member of a group passes to the native kernel instead of
    /// its own shadow, or <see langword="null"/> when the parameter is no converted candidate.
    /// </summary>
    public static (string Member, string Pointer)? CpuBufferPointer(in LaunchAliasPlan plan, int parameterIndex)
    {
        if (!plan.IsConvertedMember(parameterIndex) || MemberTest(plan, parameterIndex) is not { } member)
        {
            return null;
        }

        var index = plan.MemberIndexOf(parameterIndex);
        return (member, $"{StagingType}.GetBufferPointer({Aliases}, {index})");
    }

    // for (int g = 0; g < __gsharp_aliases.GroupCount; g++)
    // { if (__gsharp_aliases.GetGroupLayout(g).ConversionKey != <key>) continue;
    //   Span<E> __gsharp_alias_host = HostAliasStaging.GetHostElements<E>(__gsharp_aliases, g, <ranges>);
    //   Span<S> __gsharp_alias_native = HostAliasStaging.GetBuffer<S>(__gsharp_aliases, g);
    //   to the device: if (<copies in>) { for (...) Marshal_<E>(ref host[i], ref native[i], <allocations>, hStream);
    //                  [HostAliasStaging.CopyToDevice(__gsharp_aliases, g, hStream);] }
    //   back:          if (<copies back>) { [HostAliasStaging.CopyToHost(__gsharp_aliases, g, hStream);]
    //                  for (...) Unmarshal_<E>(ref host[i], ref native[i], [<CUDA allocations or CPU host arrays>, ]hStream); } }
    // [WHY] The members of a group of converted elements are one memory on the host; converting the group as a whole
    // into one buffer in the device layout lets each member address its elements in it, so a write through one member
    // is seen through the others. A launch without such a group never gets here (no groups)
    private static void WriteConversions(SourceWriter writer, in LaunchAliasPlan plan, bool toDevice, bool isCuda,
        bool resolves, string? cpuArrays = null)
    {
        foreach (var conversion in plan.Conversions)
        {
            writer.AppendLine($"for (int {Group} = 0; {Group} < {Aliases}.GroupCount; {Group}++)");
            using (writer.Scope())
            {
                var layout = $"{Aliases}.GetGroupLayout({Group})";
                writer.AppendLine($"if ({layout}.ConversionKey != {conversion.Key}) continue;");
                writer.Append($"{HostTypeNames.Span}<{conversion.HostType}> {Host} = ");
                writer.AppendLine($"{StagingType}.GetHostElements<{conversion.HostType}>({Aliases}, {Group}, " +
                    $"{AliasRangeEmitter.RangesSpan(plan.Ranges, plan.HasHeldArrays)});");
                writer.Append($"{HostTypeNames.Span}<{conversion.ShadowType}> {Native} = ");
                writer.AppendLine($"{StagingType}.GetBuffer<{conversion.ShadowType}>({Aliases}, {Group});");
                if (!toDevice && conversion.UnmarshalArraysMethod is not null)
                {
                    writer.AppendLine($"if ({layout}.CopiesBack)");
                    using (writer.Scope())
                    {
                        WriteConversionLoop(writer, conversion, toDevice, isCuda, resolves, cpuArrays);
                    }

                    writer.AppendLine("else");
                    using (writer.Scope())
                    {
                        WriteConversionLoop(writer, conversion, toDevice, isCuda, resolves, cpuArrays, arraysOnly: true);
                    }
                }
                else
                {
                    writer.AppendLine($"if ({layout}.{(toDevice ? "CopiesIn" : "CopiesBack")})");
                    using (writer.Scope())
                    {
                        WriteConversionLoop(writer, conversion, toDevice, isCuda, resolves, cpuArrays);
                    }
                }
            }
        }
    }

    private static void WriteConversionLoop(SourceWriter writer, in AliasConversion conversion, bool toDevice,
        bool isCuda, bool resolves, string? cpuArrays, bool arraysOnly = false)
    {
        writer.AppendLineIf(isCuda && !toDevice && !arraysOnly, $"{StagingType}.CopyToHost({Aliases}, {Group}, hStream);");
        writer.AppendLine($"for (int {Index} = 0; {Index} < {Host}.Length; {Index}++)");
        using (writer.Scope())
        {
            var elements = arraysOnly
                ? $"in {Host}[{Index}], ref {Native}[{Index}]"
                : $"ref {Host}[{Index}], ref {Native}[{Index}]";
            var method = toDevice ? conversion.MarshalMethod
                : arraysOnly ? conversion.UnmarshalArraysMethod
                : conversion.UnmarshalMethod;
            writer.AppendLine(toDevice
                ? $"{method}({elements}, {conversion.Allocations}, hStream);"
                : $"{method}({elements}, {HeldArrayWriteBack.UnmarshalTail(!resolves ? null : isCuda ? conversion.Allocations : cpuArrays)});");
        }

        writer.AppendLineIf(isCuda && toDevice, $"{StagingType}.CopyToDevice({Aliases}, {Group}, hStream);");
    }

    /// <summary>The device address of member <paramref name="parameterIndex"/>.</summary>
    public static string DevicePointer(in LaunchAliasPlan plan, int parameterIndex) =>
        $"{Aliases}.GetDevicePointer({plan.MemberIndexOf(parameterIndex)})";

    // <declarations> [try {]   (CPU, around WriteCpuGroups and the copies)
    // [WHY] The held arrays stay pinned until the arguments took their copies; a launch that throws on the way (an
    // overlap that no address aligns, a view that cannot share its group's copy) unpins them in the finally block
    // (WriteCpuHeldRelease) instead of leaving them to the finalizer
    /// <summary>
    /// CPU: declares the groups of the launch and, when struct arguments hold arrays, opens the <c>try</c> block that
    /// <see cref="WriteCpuHeldRelease"/> closes.
    /// </summary>
    public static SourceWriterScope WriteCpuHeldTry(SourceWriter writer, in LaunchAliasPlan plan)
    {
        WriteDeclaration(writer, plan);
        if (!plan.HasHeldArrays)
        {
            return default;
        }

        writer.AppendLine("try");
        return writer.Scope();
    }

    // <pins> { __gsharp_aliases = HostAliasGroups.Find(...); <copies> }
    /// <summary>
    /// CPU: finds the groups and opens the scope that keeps the arguments pinned while the launcher makes its copies
    /// (<see cref="WriteCpuMemberCopy"/>), or returns an empty scope when the launcher compares nothing.
    /// </summary>
    public static SourceWriterScope WriteCpuGroups(SourceWriter writer, in ArraySharingPlan sharing)
    {
        var plan = sharing.Aliases;
        if (!plan.IsActive)
        {
            return default;
        }

        writer.AppendLine(plan.ChecksAlignmentOnly
            ? "// Throw for overlapping arguments that no CUDA address aligns, as the CUDA launcher does"
            : "// Find the arguments that overlap: the [In] members of a group share one copy");
        WriteHeldArrays(writer, sharing, isCuda: false);
        var scope = AliasRangeEmitter.WritePinnedRanges(writer, plan.Ranges);
        WriteCpuFind(writer, plan);
        WriteClearedOutArguments(writer, sharing);
        return scope;
    }

    // __gsharp_aliases = HostAliasGroups.Find(<ranges>, <traits>, <names>, <CUDA alignments>);
    // HostAliasGroups.ThrowIfNoDeviceAlignment(<the same arguments>);   when the launcher keeps no group
    // [WHY] The CUDA alignments make an overlap that CUDA rejects throw on the CPU paths too (#1858); the held arrays
    // add theirs at run time, as they add their ranges
    private static void WriteCpuFind(SourceWriter writer, in LaunchAliasPlan plan)
    {
        writer.Append(plan.ChecksAlignmentOnly
            ? $"{GroupsType}.ThrowIfNoDeviceAlignment"
            : $"{Aliases} = {GroupsType}.Find");
        using (writer.Parentheses())
        {
            writer.Append($"{AliasRangeEmitter.RangesSpan(plan.Ranges, plan.HasHeldArrays)}, ");
            AliasRangeEmitter.WriteTraitsArgument(writer, plan.Ranges, plan.HasHeldArrays);
            writer.Append(", ");
            AliasRangeEmitter.WriteNamesArgument(writer, plan.Ranges, plan.HasHeldArrays);
            writer.Append(", ");
            writer.AppendIf(plan.HasHeldArrays, $"{Held}.CombineDeviceAlignments(");
            if (plan.Ranges.Length == 0)
            {
                writer.Append("global::System.ReadOnlySpan<int>.Empty");
            }
            else
            {
                writer.Append("stackalloc int[] ");
                using (writer.Braces())
                {
                    for (var k = 0; k < plan.Ranges.Length; k++)
                    {
                        writer.AppendIf(k > 0, ", ");
                        writer.Append($"{plan.Ranges[k].DeviceAlignment}");
                    }
                }
            }

            writer.AppendIf(plan.HasHeldArrays, ")");
        }

        writer.AppendLine(";");
    }

    // if (__gsharp_aliases != null)
    // { __gsharp_alias_held.ShareCopies(__gsharp_aliases, <n>, <ranges>, __gsharp_array_copies); }
    // [WHY] A held array in a group of [In] arguments is copied once, with the group, and every holder of it takes that
    // copy (HostArrayCopies), so that a write through the field is seen through the slice (#1849). After the table of
    // the launch is declared, before the arguments take their copies
    /// <summary>CPU: gives the held arrays of the groups their group's copy in the launch's copy table.</summary>
    public static void WriteCpuHeldCopies(SourceWriter writer, in ArraySharingPlan sharing)
    {
        var plan = sharing.Aliases;
        if (!plan.HasHeldArrays || !sharing.UsesCopyTable)
        {
            return;
        }

        var ranges = AliasRangeEmitter.RangesSpan(plan.Ranges, heldArrays: true);
        writer.AppendLine($"if ({Aliases} != null)");
        using (writer.Scope())
        {
            var copies = GSharpInternalNames.Launcher.ArrayCopies;
            writer.AppendLine($"{Held}.ShareCopies({Aliases}, {plan.Ranges.Length}, {ranges}, {copies});");
        }
    }

    // finally { __gsharp_alias_held?.Free(); }   closing WriteCpuHeldTry
    /// <summary>CPU: unpins the held arrays, after the arguments took their copies or when the launch threw.</summary>
    public static void WriteCpuHeldRelease(SourceWriter writer, in LaunchAliasPlan plan)
    {
        if (!plan.HasHeldArrays)
        {
            return;
        }

        writer.AppendLine("finally");
        using (writer.Scope())
        {
            writer.AppendLine($"{Held}?.Free();");
        }
    }

    // if (!(__gsharp_aliases?.IsMember(<k>) == true)) <out name> = default;   for each out struct that holds arrays
    // [WHY] An out argument that no other argument refers to is cleared, as it always was; one that does keeps the
    // caller's value, which C# reads through the ref or in parameter that refers to the same variable (#1841)
    private static void WriteClearedOutArguments(SourceWriter writer, in ArraySharingPlan sharing)
    {
        var plan = sharing.Aliases;
        for (var k = 0; k < plan.Candidates.Length; k++)
        {
            var shape = sharing.Parameters[plan.Candidates[k]];
            if (shape.RefKind == RefKind.Out && shape.HasArrayFields)
            {
                writer.AppendLine($"if (!({MemberTest(plan, plan.Candidates[k])})) {shape.Identifier} = default;");
            }
        }
    }

    /// <summary>
    /// CPU: declares the <c>ref readonly</c> locals for <c>in</c> parameters that may rebind to an all-<c>[In]</c>
    /// group copy, initialized to the caller's variables before <see cref="WriteCpuHeldTry"/> opens its scope.
    /// </summary>
    public static void WriteCpuInReferenceDeclarations(SourceWriter writer, in ArraySharingPlan sharing)
    {
        for (var i = 0; i < sharing.Parameters.Length; i++)
        {
            if (!sharing.TakesInReferenceGroupCopy(i))
            {
                continue;
            }

            var shape = sharing.Parameters[i];
            var local = KernelHostNames.GetLocal(LauncherLocal.AliasReference, shape);
            writer.AppendLine($"ref readonly {shape.TypeName} {local} = ref {shape.Identifier};");
        }
    }

    /// <summary>
    /// CPU: rebinds the <c>ref readonly</c> local of <c>in</c> parameter <paramref name="parameterIndex"/> into its
    /// group's copy when every member of the group is copied in only.
    /// </summary>
    public static void WriteCpuInReferenceCopy(SourceWriter writer, in ArraySharingPlan sharing, int parameterIndex)
    {
        var shape = sharing.Parameters[parameterIndex];
        var local = KernelHostNames.GetLocal(LauncherLocal.AliasReference, shape);
        var call = CopyCall(sharing, parameterIndex, "GetHostReference", shape.TypeName);
        writer.AppendLine($"{local} = ref {call}in {local});");
    }

    // Span: if (HostAliasCopies.TryGetHostView<T>(__gsharp_aliases, <k>, <ranges>, out Span<T> copy))
    //     { <name> = copy; }
    // Memory: if (HostAliasCopies.TryGetHostMemory<T>(..., out Memory<T> copy[, <copies>, <CopyArrays_>]))
    //     { <name> = copy; }
    // Others: if (HostAliasCopies.TryGetHostCopy<T>(..., out T[]? copy, out int start[, ...]))
    //     { <name> = <over copy>; }
    // [WHY] A member of a group that is written back gets the caller's memory, as it did; the members of a group of
    // [In] arguments get one copy, so that a write through one is seen through the others, as on the device. A member
    // of another element type views the copy (bytes for a span, a MemoryManager for a Memory)
    /// <summary>CPU: the statement that gives member <paramref name="parameterIndex"/> its group's copy.</summary>
    public static void WriteCpuMemberCopy(SourceWriter writer, in ArraySharingPlan sharing, int parameterIndex)
    {
        var shape = sharing.Parameters[parameterIndex];
        var copy = KernelHostNames.GetLocal(LauncherLocal.AliasCopy, shape);
        var element = ConvertedArrayEmitter.GetElementTypeName(shape);
        var copyArrays = shape.Cpu.ConvertedElementCopyArraysMethodName;
        var view = shape.Container switch
        {
            ArrayContainerKind.Span or ArrayContainerKind.ReadOnlySpan when copyArrays is null => "Span",
            ArrayContainerKind.Memory or ArrayContainerKind.ReadOnlyMemory => "Memory",
            _ => null
        };
        if (view is null)
        {
            WriteCpuTypedCopy(writer, sharing, parameterIndex);
            return;
        }

        var method = view == "Span" ? "TryGetHostView" : "TryGetHostMemory";
        writer.Append($"if ({CopyCall(sharing, parameterIndex, method, element)}");
        writer.Append($"out global::System.{view}<{element}> {copy}");
        writer.AppendLine(view == "Memory" ? $"{ArraysArguments(copyArrays)}))" : "))");
        using (writer.Scope())
        {
            writer.AppendLine($"{shape.Identifier} = {copy};");
        }
    }

    /// <summary>
    /// CPU: whether any held source in <paramref name="sharing"/> holds non-array view fields, whose <c>Memory</c>
    /// views must let top-level typed array candidates create the group's host copy first.
    /// </summary>
    public static bool HasHeldViewSources(in ArraySharingPlan sharing) =>
        sharing.Aliases.HasHeldArrays &&
        sharing.Aliases.HeldSources
            .AsStackEnumerable()
            .Any(sharing.Parameters, static (index, ps) => ps[index].HoldsViewFields);

    // if (__gsharp_aliases != null)
    // { HostAliasCopies.TryGetHostCopy<T>(__gsharp_aliases, <k>, <ranges>, out _, out _); ... }
    // with one call per member that needs a typed array (T[], ArraySegment, ImmutableArray)
    // [WHY] The copy of a group takes the element type of its first request; the members that need a typed array ask
    // first, so that a span or Memory member of another element type views their copy instead of typing it
    /// <summary>CPU: makes the typed copies of the groups before the members take them.</summary>
    public static void WriteCpuTypedCopiesFirst(SourceWriter writer, in ArraySharingPlan sharing,
        bool? withCopyArrays = null)
    {
        var plan = sharing.Aliases;
        if (!plan.IsActive || !plan.Candidates
                .AsStackEnumerable()
                .Any((sharing, withCopyArrays), static (parameterIndex, state) =>
                    NeedsTypedCopy(state.sharing, parameterIndex, state.withCopyArrays)))
        {
            return;
        }

        writer.AppendLine($"if ({Aliases} != null)");
        using (writer.Scope())
        {
            foreach (var parameterIndex in plan.Candidates)
            {
                if (NeedsTypedCopy(sharing, parameterIndex, withCopyArrays))
                {
                    var shape = sharing.Parameters[parameterIndex];
                    var call = CopyCall(sharing, parameterIndex, "TryGetHostCopy",
                        ConvertedArrayEmitter.GetElementTypeName(shape));
                    var arrays = ArraysArguments(shape.Cpu.ConvertedElementCopyArraysMethodName);
                    writer.AppendLine($"{call}out _, out _{arrays});");
                }
            }
        }
    }

    // A member that may take its group's copy and needs a typed array for it
    private static bool NeedsTypedCopy(in ArraySharingPlan sharing, int parameterIndex,
        bool? withCopyArrays = null) =>
        sharing.Parameters[parameterIndex] is { IsArray: true } shape &&
        sharing.Aliases.MayTakeGroupCopy(parameterIndex) &&
        shape.Container is ArrayContainerKind.Array or ArrayContainerKind.ArraySegment
            or ArrayContainerKind.ImmutableArray &&
        (withCopyArrays is null ||
            (shape.Cpu.ConvertedElementCopyArraysMethodName is not null) == withCopyArrays.Value);

    // if (HostAliasCopies.TryGetHostCopy<T>(..., out T[]? copy, out int start[, ...]))
    // { <name> = <container over copy>; }
    private static void WriteCpuTypedCopy(SourceWriter writer, in ArraySharingPlan sharing, int parameterIndex)
    {
        var shape = sharing.Parameters[parameterIndex];
        var copy = KernelHostNames.GetLocal(LauncherLocal.AliasCopy, shape);
        var start = KernelHostNames.GetLocal(LauncherLocal.AliasStart, shape);
        var element = ConvertedArrayEmitter.GetElementTypeName(shape);
        var arrays = ArraysArguments(shape.Cpu.ConvertedElementCopyArraysMethodName);
        writer.Append($"if ({CopyCall(sharing, parameterIndex, "TryGetHostCopy", element)}");
        writer.AppendLine($"out {element}[]? {copy}, out int {start}{arrays}))");
        using (writer.Scope())
        {
            var length = shape.LengthExpression;
            writer.AppendLine(shape.Container switch
            {
                ArrayContainerKind.Array => $"{shape.Identifier} = {copy};",
                ArrayContainerKind.Span or ArrayContainerKind.ReadOnlySpan =>
                    $"{shape.Identifier} = {copy}.AsSpan({start}, {length});",
                ArrayContainerKind.ArraySegment =>
                    $"{shape.Identifier} = new global::System.ArraySegment<{element}>({copy}, {start}, {length});",
                _ => $"{shape.Identifier} = {ImmutableCollectionsMarshalType}.AsImmutableArray({copy});"
            });
        }
    }

    // HostAliasCopies.<method><<T>>(__gsharp_aliases, <k>, <ranges>,   (the out arguments follow)
    private static string CopyCall(in ArraySharingPlan sharing, int parameterIndex, string method, string element) =>
        $"{CopiesType}.{method}<{element}>({Aliases}, {sharing.Aliases.MemberIndexOf(parameterIndex)}, " +
        $"{AliasRangeEmitter.RangesSpan(sharing.Aliases.Ranges, sharing.Aliases.HasHeldArrays)}, ";

    // ", <copies>, <CopyArrays_>": an element that holds arrays gets copies of them too, through the launch's
    // HostArrayCopies; empty for other elements
    private static string ArraysArguments(string? copyArrays) =>
        copyArrays is null ? "" : $", {GSharpInternalNames.Launcher.ArrayCopies}, {copyArrays}";
}
