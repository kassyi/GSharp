using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Plans and writes how the launchers pass a <c>ref</c> / <c>out</c> array parameter that the kernel may assign
/// (<see cref="KernelParameterKind.ArrayReference"/>) and give the caller the array the kernel left in it.
/// </summary>
/// <remarks>
/// The kernel takes a pointer to a slot that holds the parameter's <c>GSharpArray</c> (a device allocation on CUDA, a
/// local of the launcher on the CPU). After the launch, and after the elements of every argument went back to the host,
/// the launcher reads the slot back. The device cannot create an array for the caller, so whatever the kernel assigned
/// is null, the parameter's own value, or one of the launch's array arguments or a slice of one: the launcher finds the
/// argument whose elements it lies within (<c>ArrayReferenceMatch.OffsetIn</c>) and assigns that argument, sliced as
/// C# would have sliced it, to the caller's variable. A value that lies within no argument throws
/// (<c>ArrayReferenceMatch.NotAnArgument</c>). Every parameter is resolved from the values the launch passed before any
/// is assigned. The <c>Launch{Kernel}Ptr</c> launchers take a <c>ref GSharpArrayProxy</c> and give the caller the proxy
/// read back as it is.
/// </remarks>
internal static class ArrayReferenceWriteBack
{
    private const string IntPtrType = HostTypeNames.IntPtr;
    private const string ArrayProxyType = HostTypeNames.ArrayProxy;
    private const string Match = HostTypeNames.ArrayReferenceMatch;
    private const string Offset = GSharpInternalNames.Launcher.ReferenceOffset;

    /// <summary>The bytes of the slot of <paramref name="shape"/>: a <c>GSharpArray</c>, or a <c>Nullable</c> of one.</summary>
    public static int SlotBytes(in KernelParameterShape shape) => shape.IsNullableValue ? 24 : 16;

    /// <summary>Whether <paramref name="kernel"/> has a parameter that goes through a slot.</summary>
    public static bool HasSlots(in KernelHostModel kernel) =>
        kernel.Parameters
            .AsStackEnumerable()
            .Any(static shape => shape.IsArrayReference);

    /// <summary>
    /// Whether the caller may pass one variable for parameters <paramref name="first"/> and <paramref name="second"/>,
    /// both <c>ref</c> / <c>out</c> arrays: C# passes one variable only to parameters of one type.
    /// </summary>
    public static bool MayBeSameVariable(in KernelParameterShape first, in KernelParameterShape second) =>
        first.IsArray && second.IsArray && first.RefKind is RefKind.Ref or RefKind.Out &&
        second.RefKind is RefKind.Ref or RefKind.Out && first.Container == second.Container &&
        first.ElementTypeName == second.ElementTypeName && first.IsNullableValue == second.IsNullableValue;

    /// <summary>
    /// Whether slot parameter <paramref name="ordinal"/> may take the slot of an earlier slot parameter, when the caller
    /// passes one variable for both (<see cref="MayBeSameVariable"/>).
    /// </summary>
    public static bool SharesSlot(in KernelHostModel kernel, int ordinal)
    {
        var parameters = kernel.Parameters;
        if (!parameters[ordinal].IsArrayReference)
        {
            return false;
        }

        // A field of a ref struct parameter that the caller may pass for it (Launch(ref s, ref s.Items))
        if (parameters[ordinal].StructFieldAliases.Length > 0)
        {
            return true;
        }

        for (var i = 0; i < ordinal; i++)
        {
            if (parameters[i].IsArrayReference && MayBeSameVariable(parameters[i], parameters[ordinal]))
            {
                return true;
            }
        }

        return false;
    }

    // if (Unsafe.AreSame(ref <later>, ref <earlier>)) throw ArrayReferenceMatch.OneProxyForTwoTypes("<kernel>", "<earlier>", "<later>");
    /// <summary>
    /// Rejects, in a <c>Launch{Kernel}Ptr</c> launcher, one proxy variable passed for two slot parameters whose types
    /// differ (<c>int[]</c> and <c>Span&lt;int&gt;</c>, <c>int[]</c> and <c>float[]</c>), which take the same
    /// <c>GSharpArrayProxy</c> there: C# cannot pass one variable for both, so the kernel has no meaning for the call.
    /// </summary>
    public static void WritePointerProxyAliasChecks(SourceWriter writer, in KernelHostModel kernel)
    {
        var parameters = kernel.Parameters;
        for (var j = 0; j < parameters.Length; j++)
        {
            for (var i = 0; i < j; i++)
            {
                var earlier = parameters[i];
                var later = parameters[j];
                // A Nullable takes a GSharpArrayProxy? and another parameter a GSharpArrayProxy: never one variable
                if (!earlier.IsArrayReference || !later.IsArrayReference ||
                    earlier.IsNullableValue != later.IsNullableValue || MayBeSameVariable(earlier, later))
                {
                    continue;
                }

                writer.Append($"if ({HostTypeNames.Unsafe}.AreSame(ref {later.Identifier}, ref {earlier.Identifier})) ");
                writer.AppendLine(
                    $"throw {Match}.OneProxyForTwoTypes({Literal(kernel.MessageName)}, {Literal(earlier.Name)}, {Literal(later.Name)});");
            }
        }
    }

    // Unsafe.AreSame(ref <name>, ref <struct>.<path>) ? <field slot> : ...
    //   : Unsafe.AreSame(ref <name>, ref <earlier>) ? <the slot the earlier one chose> : ... : <own slot>
    // [WHY] In C# an assignment through either parameter is what the other reads, so both pass one slot; the
    // comparison of the two references is the only cost, and only for parameters of one type. A field of a ref struct
    // parameter that the caller passed for the parameter is that slot in the struct's own copy, which the kernel
    // reads and writes as the struct's field (#2541)
    private static void WriteSlotChoice(SourceWriter writer, in KernelHostModel kernel, int ordinal,
        Func<KernelParameterShape, string> slot, Func<KernelParameterShape, string, string>? fieldSlot)
    {
        var parameters = kernel.Parameters;
        var shape = parameters[ordinal];
        // The pointer launchers take the struct as the caller's native value or device pointer: no field to compare
        if (fieldSlot is not null)
        {
            foreach (var alias in shape.StructFieldAliases)
            {
                var holder = parameters[alias.StructOrdinal];
                writer.Append(
                    $"{HostTypeNames.Unsafe}.AreSame(ref {shape.Identifier}, ref {holder.Identifier}.{alias.Path}) ? {fieldSlot(holder, alias.Path)} : ");
            }
        }

        for (var i = 0; i < ordinal; i++)
        {
            var earlier = parameters[i];
            if (earlier.IsArrayReference && MayBeSameVariable(earlier, shape))
            {
                // [WHY] The slot the earlier parameter chose (a struct's field, or a slot before it), not its own one;
                // without a field it chose the same slot as this comparison chain does
                var earlierSlot = SharesSlot(kernel, i) && HasStructFieldAliases(kernel)
                    ? KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, earlier)
                    : slot(earlier);
                writer.Append(
                    $"{HostTypeNames.Unsafe}.AreSame(ref {shape.Identifier}, ref {earlier.Identifier}) ? {earlierSlot} : ");
            }
        }

        writer.Append(slot(shape));
    }

    private static bool HasStructFieldAliases(in KernelHostModel kernel) =>
        kernel.Parameters
            .AsStackEnumerable()
            .Any(static shape => shape.StructFieldAliases.Length > 0);

    // <type> __gsharp_before_<n> = <name>;   for each slot parameter that may be a field of a struct argument
    /// <summary>
    /// Keeps, before the launch, the caller's array of each <c>ref</c> / <c>out</c> array parameter that may be a field
    /// of a <c>ref</c> struct argument (<c>Launch(ref s, ref s.Items)</c>): the struct's write-back assigns the field,
    /// and so the variable, before the parameters are resolved, which compare the kernel's value with the arrays the
    /// launch passed.
    /// </summary>
    public static void WriteArgumentsBefore(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            writer.AppendLineIf(shape.IsArrayReference && shape.StructFieldAliases.Length > 0,
                $"{shape.TypeName} {KernelHostNames.GetLocal(LauncherLocal.ArgumentBefore, shape)} = {shape.Identifier};");
        }
    }

    /// <summary>
    /// The caller's array of <paramref name="argument"/> as the launch passed it (<see cref="WriteArgumentsBefore"/>).
    /// The copy back of its elements and its claim (<c>ClaimCopyBack</c>) name this array: the write-back of a ref
    /// struct whose field the argument is may already have assigned the field the array the kernel stored there.
    /// </summary>
    internal static string ValueBefore(in KernelParameterShape argument) =>
        argument.IsArrayReference && argument.StructFieldAliases.Length > 0
            ? KernelHostNames.GetLocal(LauncherLocal.ArgumentBefore, argument)
            : argument.ValueExpression;

    // ArrayReferenceMatch.ThrowIfCapturing(hStream, "<kernel>", "<first slot parameter>");
    /// <summary>
    /// Rejects a CUDA launch with a slot on a stream that is being captured into a CUDA graph, before the launcher does
    /// anything the caller could see (the launch epoch, whose abort word a captured node would clear, an allocation, a
    /// copy, the clearing of an out parameter): the launcher synchronizes to read the slot back, and a captured copy
    /// would record the address of a buffer on the launcher's stack.
    /// </summary>
    public static void WriteCudaCaptureCheck(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            if (shape.IsArrayReference)
            {
                writer.AppendLine(
                    $"{Match}.ThrowIfCapturing(hStream, {Literal(kernel.MessageName)}, {Literal(shape.Name)});");
                return;
            }
        }
    }

    /// <summary>Plans the write-back of every <see cref="KernelParameterKind.ArrayReference"/> of <paramref name="kernel"/>.</summary>
    public static ImmutableArray<ArrayReferenceTarget> Plan(in KernelHostModel kernel)
    {
        var targets = ImmutableArray.CreateBuilder<ArrayReferenceTarget>();
        var parameters = kernel.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            var target = parameters[i];
            if (!target.IsArrayReference)
            {
                continue;
            }

            var candidates = ImmutableArray.CreateBuilder<ArrayReferenceCandidate>();
            AddCandidate(candidates, target, target);
            for (var j = 0; j < parameters.Length; j++)
            {
                if (j != i)
                {
                    AddCandidate(candidates, target, parameters[j]);
                }
            }

            targets.Add(new ArrayReferenceTarget(i, GetNullValue(target), candidates.ToImmutable()));
        }

        return targets.ToImmutable();
    }

    // An argument of the same element type whose container converts to the target's
    private static void AddCandidate(ImmutableArray<ArrayReferenceCandidate>.Builder candidates,
        in KernelParameterShape target, in KernelParameterShape candidate)
    {
        if (candidate.IsArray && candidate.ElementTypeName == target.ElementTypeName &&
            GetConversion(target.Container, candidate.Container) is { } conversion)
        {
            candidates.Add(new ArrayReferenceCandidate(candidate.Ordinal, conversion));
        }
    }

    // The conversions that an assignment in the kernel can make: an implicit conversion of the argument's container to
    // the target's, followed by a slice (a T[] or an ImmutableArray<T> cannot be sliced into its own type)
    private static ArrayReferenceConversion? GetConversion(ArrayContainerKind target, ArrayContainerKind candidate) =>
        (target, candidate) switch
        {
            (ArrayContainerKind.Array, ArrayContainerKind.Array) => ArrayReferenceConversion.Whole,
            (ArrayContainerKind.ImmutableArray, ArrayContainerKind.ImmutableArray) => ArrayReferenceConversion.Whole,
            (ArrayContainerKind.Span or ArrayContainerKind.ReadOnlySpan,
                ArrayContainerKind.Array or ArrayContainerKind.ArraySegment) => ArrayReferenceConversion.AsSpan,
            (ArrayContainerKind.Span, ArrayContainerKind.Span) => ArrayReferenceConversion.Slice,
            (ArrayContainerKind.ReadOnlySpan, ArrayContainerKind.Span or ArrayContainerKind.ReadOnlySpan) =>
                ArrayReferenceConversion.Slice,
            (ArrayContainerKind.Span, ArrayContainerKind.Memory) => ArrayReferenceConversion.MemorySpan,
            (ArrayContainerKind.ReadOnlySpan, ArrayContainerKind.Memory or ArrayContainerKind.ReadOnlyMemory) =>
                ArrayReferenceConversion.MemorySpan,
            (ArrayContainerKind.ReadOnlySpan, ArrayContainerKind.ImmutableArray) =>
                ArrayReferenceConversion.ImmutableSpan,
            (ArrayContainerKind.Memory or ArrayContainerKind.ReadOnlyMemory,
                ArrayContainerKind.Array or ArrayContainerKind.ArraySegment) => ArrayReferenceConversion.AsMemory,
            (ArrayContainerKind.Memory, ArrayContainerKind.Memory) => ArrayReferenceConversion.Slice,
            (ArrayContainerKind.ReadOnlyMemory, ArrayContainerKind.Memory or ArrayContainerKind.ReadOnlyMemory) =>
                ArrayReferenceConversion.Slice,
            (ArrayContainerKind.ReadOnlyMemory, ArrayContainerKind.ImmutableArray) =>
                ArrayReferenceConversion.ImmutableMemory,
            (ArrayContainerKind.ArraySegment, ArrayContainerKind.Array) => ArrayReferenceConversion.NewSegment,
            (ArrayContainerKind.ArraySegment, ArrayContainerKind.ArraySegment) => ArrayReferenceConversion.Slice,
            _ => null
        };

    private static string GetNullValue(in KernelParameterShape target)
    {
        var element = ConvertedArrayEmitter.GetElementTypeName(target);
        return target.Container switch
        {
            ArrayContainerKind.Array => "null",
            ArrayContainerKind.Span => $"default({HostTypeNames.Span}<{element}>)",
            ArrayContainerKind.ReadOnlySpan => $"default({HostTypeNames.ReadOnlySpan}<{element}>)",
            ArrayContainerKind.Memory => $"default(global::System.Memory<{element}>)",
            ArrayContainerKind.ReadOnlyMemory => $"default(global::System.ReadOnlyMemory<{element}>)",
            ArrayContainerKind.ArraySegment => $"default(global::System.ArraySegment<{element}>)",
            ArrayContainerKind.ImmutableArray =>
                $"default(global::System.Collections.Immutable.ImmutableArray<{element}>)",
            _ => throw new InvalidOperationException($"Parameter '{target.Identifier}' is not an array-like type.")
        };
    }

    /// <summary>
    /// <c>IntPtr __gsharp_slot_&lt;n&gt; = IntPtr.Zero;</c> for each slot of a CUDA launcher, which the cleanup frees.
    /// </summary>
    public static void WriteCudaSlotDeclarations(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            writer.AppendLineIf(shape.IsArrayReference,
                $"{IntPtrType} {KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape)} = {IntPtrType}.Zero;");
        }
    }

    // CudaException.ThrowIfError(cuMemAllocAsync(out __gsharp_slot_<n>, (IntPtr)<bytes>, hStream));
    // <copy of the argument's GSharpArray (or Nullable of one) into the slot>
    // __gsharp_kernel_params[<n>] = &__gsharp_slot_<n>;
    /// <summary>
    /// Writes the slot of a CUDA argument whose <c>GSharpArray</c> (or <c>Nullable</c> of one) is at
    /// <paramref name="argument"/>, and passes its device address as the kernel argument.
    /// </summary>
    public static void WriteCudaSlot(SourceWriter writer, in KernelParameterShape shape, int paramIndex,
        string argument)
    {
        var slot = KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape);
        var bytes = SlotBytes(shape).ToString(CultureInfo.InvariantCulture);
        writer.AppendLine($"// Pass ref/out array through a device slot: {shape.Identifier}");
        KernelLaunchEmitter.WriteDeviceAllocation(writer, slot, bytes);
        KernelLaunchEmitter.WriteSynchronizedCopy(writer, KernelLaunchEmitter.CopyDirection.HostToDevice, slot,
            $"({IntPtrType}){argument}", bytes);
        writer.AppendLine($"{KernelLaunchEmitter.KernelParams}[{paramIndex}] = &{slot};");
    }

    // IntPtr __gsharp_slot_at_<n> = Unsafe.AreSame(ref <name>, ref <earlier>) ? __gsharp_slot_<earlier> : __gsharp_slot_<n>;
    // __gsharp_kernel_params[<n>] = &__gsharp_slot_at_<n>;
    /// <summary>
    /// Gives each CUDA slot parameter that the caller may have passed the variable of an earlier one for the slot of
    /// that one when it did (<see cref="SharesSlot"/>), after every slot is written.
    /// </summary>
    public static void WriteCudaSlotSharing(SourceWriter writer, in KernelHostModel kernel, bool isDevicePtr)
    {
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            if (!SharesSlot(kernel, i))
            {
                continue;
            }

            var shared = KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, kernel.Parameters[i]);
            writer.Append($"{IntPtrType} {shared} = ");
            WriteSlotChoice(writer, kernel, i, static shape => KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape),
                isDevicePtr ? null : CudaFieldSlot);
            writer.AppendLine(";");
            writer.AppendLine($"{KernelLaunchEmitter.KernelParams}[{i}] = &{shared};");
        }
    }

    // IntPtr* __gsharp_back_<n> = stackalloc IntPtr[2 or 3]; <copy of the slot into it>
    /// <summary>Reads every slot of a CUDA launch back to the host, after the launch and the copies of the elements.</summary>
    public static void WriteCudaReadBack(SourceWriter writer, in KernelHostModel kernel)
    {
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            var shape = kernel.Parameters[i];
            if (!shape.IsArrayReference)
            {
                continue;
            }

            var back = KernelHostNames.GetLocal(LauncherLocal.ReferenceReadBack, shape);
            var bytes = SlotBytes(shape);
            var slot = KernelHostNames.GetLocal(
                SharesSlot(kernel, i) ? LauncherLocal.SharedReferenceSlot : LauncherLocal.ReferenceSlot, shape);
            writer.AppendLine($"// Read back ref/out array: {shape.Identifier}");
            writer.AppendLine($"{IntPtrType}* {back} = stackalloc {IntPtrType}[{bytes / 8}];");
            KernelLaunchEmitter.WriteSynchronizedCopy(writer, KernelLaunchEmitter.CopyDirection.DeviceToHost,
                $"({IntPtrType}){back}", slot, bytes.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// Gives the caller of a CUDA launcher what the kernel left in each slot: the proxy as it is for
    /// <c>Launch{Kernel}Ptr</c>, the argument it resolves to for <c>Launch{Kernel}</c>.
    /// </summary>
    public static void WriteCudaAssignments(SourceWriter writer, in KernelHostModel kernel, bool isDevicePtr)
    {
        if (isDevicePtr)
        {
            foreach (var shape in kernel.Parameters)
            {
                if (shape.IsArrayReference)
                {
                    var back = KernelHostNames.GetLocal(LauncherLocal.ReferenceReadBack, shape);
                    writer.AppendLine($"{shape.Identifier} = {CudaReadBackValue(shape, back, nullable: true)};");
                }
            }

            return;
        }

        WriteResolutions(writer, kernel, Plan(kernel), new Sources(IsCuda: true, Cpu: default));
    }

    // if (__gsharp_slot_<n> != IntPtr.Zero) cuMemFreeAsync(__gsharp_slot_<n>, hStream);
    /// <summary>Frees every slot of a CUDA launch.</summary>
    public static void WriteCudaFree(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            if (shape.IsArrayReference)
            {
                var slot = KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape);
                writer.AppendLine(
                    $"if ({slot} != {IntPtrType}.Zero) {HostTypeNames.CudaDriverApi}.cuMemFreeAsync({slot}, hStream);");
            }
        }
    }

    /// <summary>
    /// <c>GSharpArrayProxy __gsharp_slot_&lt;n&gt; = &lt;the argument's proxy&gt;;</c> for each slot of a CPU launcher
    /// that is not a <c>Nullable</c> (<see cref="CpuNativeArgumentForm.SlotAddress"/>): the proxy that
    /// <c>Launch{Kernel}</c> builds from the pinned array, or a copy of the caller's proxy for
    /// <c>Launch{Kernel}Ptr</c>. A <c>Nullable</c> one is the nullable proxy (<see cref="CpuNativeCallEmitter.WriteNullableProxies"/>).
    /// </summary>
    public static void WriteCpuSlots(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments, bool copyCallerProxy)
    {
        var parameters = kernel.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (arguments.Arguments[i].Form != CpuNativeArgumentForm.SlotAddress)
            {
                continue;
            }

            var shape = parameters[i];
            writer.Append($"{ArrayProxyType} {KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape)} = ");
            if (copyCallerProxy)
            {
                CpuNativeCallEmitter.WriteProxyCopy(writer, shape.Identifier);
            }
            else
            {
                CpuNativeCallEmitter.WriteArrayProxy(writer, shape, arguments.Arguments[i].Group);
            }

            writer.AppendLine(";");
        }

        WriteCpuSlotSharing(writer, kernel, arguments, copyCallerProxy);
    }

    // <slot type>* __gsharp_slot_at_<n> = Unsafe.AreSame(ref <name>, ref <earlier>) ? &<earlier slot> : &<own slot>;
    // The native call passes it for a parameter that SharesSlot, and the slot is read back through it
    private static void WriteCpuSlotSharing(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments, bool isPointerLauncher)
    {
        var plan = arguments;
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            if (!SharesSlot(kernel, i))
            {
                continue;
            }

            var shape = kernel.Parameters[i];
            var type = shape.IsNullableValue ? $"global::System.Nullable<{ArrayProxyType}>" : ArrayProxyType;
            writer.Append($"{type}* {KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, shape)} = ");
            WriteSlotChoice(writer, kernel, i, static slotShape => "&" + CpuSlot(slotShape),
                isPointerLauncher ? null : (holder, path) => CpuFieldSlot(holder, path, plan.Arguments[holder.Ordinal].Group));
            writer.AppendLine(";");
        }
    }

    // (IntPtr)((byte*)__gsharp_d_<s> + ((byte*)&__gsharp_native_<s>.<path> - (byte*)&__gsharp_native_<s>))
    // The device address of the field in the struct's device copy: the offset of the field in the native shadow struct,
    // which is the device layout
    private static string CudaFieldSlot(KernelParameterShape holder, string path)
    {
        var native = KernelHostNames.GetLocal(LauncherLocal.Native, holder);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, holder);
        return $"({IntPtrType})((byte*){device} + ((byte*)&{native}.{path} - (byte*)&{native}))";
    }

    // &__gsharp_native_<s>.<path>: the field in the native shadow struct that the CPU kernel reads and writes
    // (<member test> ? &((<shadow>*)<group buffer>)-><path> : &__gsharp_native_<s>.<path>)
    // [WHY] A struct argument in a group of overlapping arguments is passed to the kernel as its place in the group's
    // buffer (CpuNativeCallEmitter), so its field is there, not in the unused native local
    private static string CpuFieldSlot(KernelParameterShape holder, string path, (string Member, string Pointer)? group)
    {
        var native = $"&{KernelHostNames.GetLocal(LauncherLocal.Native, holder)}.{path}";
        return group is { } member
            ? $"({member.Member} ? &(({holder.AotStructPath}*){member.Pointer})->{path} : {native})"
            : native;
    }

    // <slot> = *__gsharp_slot_at_<n>;   for each slot that SharesSlot, after the native call
    private static void WriteCpuSharedSlotReads(SourceWriter writer, in KernelHostModel kernel)
    {
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            var shape = kernel.Parameters[i];
            writer.AppendLineIf(SharesSlot(kernel, i),
                $"{CpuSlot(shape)} = *{KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, shape)};");
        }
    }

    /// <summary>
    /// Gives the caller of a CPU launcher what the kernel left in each slot, inside the <c>fixed</c> statements of the
    /// call: the proxy as it is for <c>Launch{Kernel}Ptr</c>, the argument it resolves to for <c>Launch{Kernel}</c>.
    /// </summary>
    public static void WriteCpuAssignments(SourceWriter writer, in KernelHostModel kernel,
        in CpuNativeArgumentPlan arguments, bool isPointerLauncher)
    {
        WriteCpuSharedSlotReads(writer, kernel);
        if (isPointerLauncher)
        {
            foreach (var shape in kernel.Parameters)
            {
                if (shape.IsArrayReference)
                {
                    writer.AppendLine($"{shape.Identifier} = {CpuSlot(shape)};");
                }
            }

            return;
        }

        WriteResolutions(writer, kernel, Plan(kernel), new Sources(IsCuda: false, Cpu: arguments));
    }

    // Where the values come from: the CUDA launcher's proxies and read-back copies, or the CPU launcher's slots and the
    // arguments of its native call
    private readonly record struct Sources(bool IsCuda, CpuNativeArgumentPlan Cpu);

    // <type> __gsharp_assigned_<n> = <resolution>; ... then <name> = __gsharp_assigned_<n>; for each target
    private static void WriteResolutions(SourceWriter writer, in KernelHostModel kernel,
        ImmutableArray<ArrayReferenceTarget> targets, in Sources sources)
    {
        foreach (var target in targets)
        {
            WriteResolution(writer, kernel, target, sources);
        }

        foreach (var target in targets)
        {
            var shape = kernel.Parameters[target.Ordinal];
            writer.AppendLine($"{shape.Identifier} = {KernelHostNames.GetLocal(LauncherLocal.ReferenceValue, shape)};");
        }
    }

    // <type> __gsharp_assigned_<n> = default;
    // if (<no value>) __gsharp_assigned_<n> = null;                                        (a Nullable)
    // else if (<value>.Data == IntPtr.Zero) __gsharp_assigned_<n> = <null value>;
    // else if (<value>.Data == <own data> && <value>.Length == <own length>) __gsharp_assigned_<n> = <name>;
    // else { int __gsharp_offset;
    //   if ((__gsharp_offset = OffsetIn(<value>, <data>, <length>, sizeof(<element>))) >= 0[ && <whole>]) __gsharp_assigned_<n> = <conversion>;
    //   ... else throw ArrayReferenceMatch.NotAnArgument("<kernel>", "<name>"); }
    private static void WriteResolution(SourceWriter writer, in KernelHostModel kernel, in ArrayReferenceTarget target,
        in Sources sources)
    {
        var shape = kernel.Parameters[target.Ordinal];
        var assigned = KernelHostNames.GetLocal(LauncherLocal.ReferenceValue, shape);
        var value = sources.IsCuda
            ? CudaReadBackValue(shape, KernelHostNames.GetLocal(LauncherLocal.ReferenceReadBack, shape), nullable: false)
            : CpuSlotValue(shape);
        writer.AppendLine($"// Write back ref/out array: {shape.Identifier}");
        writer.AppendLine($"{shape.TypeName} {assigned} = default;");
        if (shape.IsNullableValue)
        {
            writer.AppendLine($"if (!({HasValue(shape, sources)})) {assigned} = null;");
            writer.Append("else ");
        }

        writer.AppendLine($"if ({value}.Data == {IntPtrType}.Zero) {assigned} = {target.NullValue};");
        writer.Append($"else if ({value}.Data == ");
        WriteCandidateData(writer, shape, sources);
        writer.Append($" && {value}.Length == ");
        WriteCandidateLength(writer, shape, sources);
        writer.AppendLine(
            $") {assigned} = {(shape.StructFieldAliases.Length > 0 ? ValueBefore(shape) : shape.Identifier)};");
        writer.AppendLine("else");
        using (writer.Scope())
        {
            writer.AppendLine($"int {Offset};");
            var size = ElementSize(shape, sources.IsCuda);
            foreach (var candidate in target.Candidates)
            {
                var argument = kernel.Parameters[candidate.Ordinal];
                writer.Append($"if (({Offset} = {Match}.OffsetIn({value}, ");
                WriteCandidateData(writer, argument, sources);
                writer.Append(", ");
                WriteCandidateLength(writer, argument, sources);
                writer.Append($", sizeof({size}))) >= 0");
                if (candidate.Conversion == ArrayReferenceConversion.Whole)
                {
                    writer.Append($" && {Offset} == 0 && {value}.Length == ");
                    WriteCandidateLength(writer, argument, sources);
                }

                writer.Append($") {assigned} = ");
                WriteConversion(writer, ValueBefore(argument), ConvertedArrayEmitter.GetElementTypeName(argument),
                    candidate.Conversion, value);
                writer.AppendLine(";");
                writer.Append("else ");
            }

            WriteHeldCandidate(writer, kernel, shape, sources, value, size);
            writer.AppendLine(
                $"throw {Match}.NotAnArgument({Literal(kernel.MessageName)}, {Literal(shape.Name)});");
        }
    }

    // if (HeldArrayResolution.TryFindHeld<E>(<regions>, <value>, sizeof(<element>), out E[]? __gsharp_held_array, out __gsharp_offset)[ && <whole>])
    //   __gsharp_assigned_<n> = <conversion of __gsharp_held_array>;
    // else
    // [WHY] A struct argument may hold the array the kernel assigned, at any depth (#2541); the launch recorded every
    // such array with the address the kernel saw before it ran, so the array is found as the launch passed it. Only a
    // launch with an argument that holds arrays writes it.
    private static void WriteHeldCandidate(SourceWriter writer, in KernelHostModel kernel,
        in KernelParameterShape shape, in Sources sources, string value, string size)
    {
        var regions = HeldArrayWriteBack.Regions(kernel, sources.IsCuda);
        if (regions is null || GetConversion(shape.Container, ArrayContainerKind.Array) is not { } conversion)
        {
            return;
        }

        const string Held = GSharpInternalNames.Launcher.HeldArray;
        var element = ConvertedArrayEmitter.GetElementTypeName(shape);
        writer.Append(
            $"if ({HostTypeNames.HeldArrayResolution}.TryFindHeld<{element}>({regions}, {value}, sizeof({size}), " +
            $"out {element}[]? {Held}, out {Offset})");
        writer.AppendIf(conversion == ArrayReferenceConversion.Whole,
            $" && {Offset} == 0 && {value}.Length == {Held}.Length");
        writer.Append($") {KernelHostNames.GetLocal(LauncherLocal.ReferenceValue, shape)} = ");
        WriteConversion(writer, Held, element, conversion, value);
        writer.AppendLine(";");
        writer.Append("else ");
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    // The GSharpArray the kernel left in the slot: *(GSharpArrayProxy*)<back>, past the HasValue word of a Nullable; with
    // nullable, a Nullable is read as GSharpArrayProxy? (the Ptr launcher's parameter type)
    private static string CudaReadBackValue(in KernelParameterShape shape, string back, bool nullable)
    {
        if (!shape.IsNullableValue)
        {
            return $"(*({ArrayProxyType}*){back})";
        }

        var proxy = $"(*({ArrayProxyType}*)({back} + 1))";
        return nullable ? $"(*(byte*){back} != 0 ? ({ArrayProxyType}?){proxy} : null)" : proxy;
    }

    // The CPU slot: the proxy local, or the nullable proxy of a Nullable
    private static string CpuSlot(in KernelParameterShape shape) =>
        KernelHostNames.GetLocal(
            shape.IsNullableValue ? LauncherLocal.NullableProxy : LauncherLocal.ReferenceSlot, shape);

    private static string CpuSlotValue(in KernelParameterShape shape) =>
        shape.IsNullableValue ? CpuSlot(shape) + ".GetValueOrDefault()" : CpuSlot(shape);

    // Whether the Nullable that the kernel left has a value: the bool in the first byte
    private static string HasValue(in KernelParameterShape shape, in Sources sources) =>
        sources.IsCuda
            ? $"*(byte*){KernelHostNames.GetLocal(LauncherLocal.ReferenceReadBack, shape)} != 0"
            : CpuSlot(shape) + ".HasValue";

    // The data address the launch passed for an argument: its CUDA proxy, or the CPU native call's proxy
    private static void WriteCandidateData(SourceWriter writer, in KernelParameterShape argument, in Sources sources)
    {
        if (sources.IsCuda)
        {
            writer.Append($"{KernelHostNames.GetLocal(LauncherLocal.Proxy, argument)}[0]");
            return;
        }

        using (writer.Parentheses())
        {
            CpuNativeCallEmitter.WriteArrayProxyData(writer, argument, sources.Cpu.Arguments[argument.Ordinal].Group);
        }
    }

    // The length the launch passed for an argument, which the caller's variable still has
    private static void WriteCandidateLength(SourceWriter writer, in KernelParameterShape argument,
        in Sources sources) =>
        writer.Append(sources.IsCuda
            ? $"((int*)({KernelHostNames.GetLocal(LauncherLocal.Proxy, argument)} + 1))[0]"
            : argument.IsArrayReference && argument.StructFieldAliases.Length > 0
                ? $"({ValueBefore(argument)}?.Length ?? 0)"
                : argument.LengthExpression);

    // The element as the kernel's memory holds it: the shadow struct of a converted element
    private static string ElementSize(in KernelParameterShape shape, bool isCuda)
    {
        var transfer = isCuda ? shape.Cuda : shape.Cpu;
        return transfer.ConvertedElementAotStructPath ?? ConvertedArrayEmitter.GetElementTypeName(shape);
    }

    // <source> is the argument (or the held array) the value lies within, <element> its element type
    private static void WriteConversion(SourceWriter writer, string source, string element,
        ArrayReferenceConversion conversion, string value)
    {
        var slice = $"{Offset}, {value}.Length";
        switch (conversion)
        {
            case ArrayReferenceConversion.Whole:
                writer.Append(source);
                break;
            case ArrayReferenceConversion.Slice:
                writer.Append($"{source}.Slice({slice})");
                break;
            case ArrayReferenceConversion.AsSpan:
                writer.Append($"{HostTypeNames.MemoryExtensions}.AsSpan({source}, {slice})");
                break;
            case ArrayReferenceConversion.MemorySpan:
                writer.Append($"{source}.Span.Slice({slice})");
                break;
            case ArrayReferenceConversion.ImmutableSpan:
                writer.Append($"{source}.AsSpan().Slice({slice})");
                break;
            case ArrayReferenceConversion.AsMemory:
                writer.Append($"{HostTypeNames.MemoryExtensions}.AsMemory({source}, {slice})");
                break;
            case ArrayReferenceConversion.ImmutableMemory:
                writer.Append($"{source}.AsMemory().Slice({slice})");
                break;
            case ArrayReferenceConversion.NewSegment:
                writer.Append(
                    $"new global::System.ArraySegment<{element}>({source}, {slice})");
                break;
            default:
                throw new InvalidOperationException("The array reference conversion has no emission.");
        }
    }
}
