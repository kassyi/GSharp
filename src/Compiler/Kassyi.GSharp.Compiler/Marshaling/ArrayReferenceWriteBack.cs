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
/// <para>
/// A kernel that fails (a G# run-time error) has assigned what it assigned before: in C# the parameter is an alias of
/// the caller's variable, so the caller's variable holds it when the exception arrives. The launchers therefore take the
/// error of the launch without throwing it (<c>Take...Error</c>, held in <c>__gsharp_launch_failure</c>), give the caller what
/// the slots hold, and throw the error last. The kernel's error wins over everything on that path: a value that is no
/// argument leaves the caller's variable as it was (a <c>ref</c> array keeps its array, an <c>out</c> array its value
/// from before the call) instead of throwing <c>NotAnArgument</c>.
/// </para>
/// <para>
/// The slot of an <c>out</c> array starts as <c>GSharpArrayProxy.UnassignedArrayData</c>, which the kernel cannot read
/// (C# definite assignment) and so replaces when it assigns the parameter, with a null array too. A slot that still holds
/// it after a failure means that the kernel stopped before the assignment, and the caller's variable keeps its value;
/// after a launch without error it is a defect of G# (<c>ArrayReferenceMatch.OutNotAssigned</c>). When the caller may
/// have passed the variable of a <c>ref</c> array as well, the slot holds the caller's array instead, which the kernel
/// reads through the <c>ref</c> parameter.
/// </para>
/// </remarks>
internal static class ArrayReferenceWriteBack
{
    private const string IntPtrType = HostTypeNames.IntPtr;
    private const string ArrayProxyType = HostTypeNames.ArrayProxy;
    private const string Match = HostTypeNames.ArrayReferenceMatch;
    private const string Offset = GSharpInternalNames.Launcher.ReferenceOffset;
    private const string Failure = GSharpInternalNames.Launcher.ReferenceFailure;
    private const string OutPending = GSharpInternalNames.Launcher.ReferenceOutPending;
    private const string UnassignedData = ArrayProxyType + ".UnassignedArrayData";

    /// <summary>The bytes of the slot of <paramref name="shape"/>: a <c>GSharpArray</c>, or a <c>Nullable</c> of one.</summary>
    public static int SlotBytes(in KernelParameterShape shape) => shape.IsNullableValue ? 24 : 16;

    /// <summary>Whether <paramref name="kernel"/> has a parameter that goes through a slot.</summary>
    public static bool HasSlots(in KernelHostModel kernel) => HasSlots(kernel.Parameters);

    /// <inheritdoc cref="HasSlots(in KernelHostModel)"/>
    public static bool HasSlots(EquatableArray<KernelParameterShape> parameters) =>
        parameters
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

        for (var i = 0; i < ordinal; i++)
        {
            if (parameters[i].IsArrayReference && MayBeSameVariable(parameters[i], parameters[ordinal]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the slot of <paramref name="shape"/> starts as <c>GSharpArrayProxy.UnassignedArrayData</c>: it is an
    /// <c>out</c> array, which the kernel cannot read before it assigns it.
    /// </summary>
    public static bool HasUnassignedSlot(in KernelParameterShape shape) =>
        shape is { RefKind: RefKind.Out, IsArrayReference: true };

    /// <summary>
    /// Whether an <c>out</c> array parameter may have been passed the variable of a <c>ref</c> array of its type: the
    /// kernel reads the caller's array through that parameter until it assigns the <c>out</c> one, so the launcher does
    /// not clear the variable (<see cref="WriteOutArrayCleared"/>) and does not mark the slot as unassigned then.
    /// </summary>
    public static bool MayShareVariableWithRef(in KernelHostModel kernel, in KernelParameterShape outArray) =>
        MayShareVariableWithRef(kernel.Parameters, outArray);

    /// <inheritdoc cref="MayShareVariableWithRef(in KernelHostModel, in KernelParameterShape)"/>
    public static bool MayShareVariableWithRef(EquatableArray<KernelParameterShape> parameters,
        in KernelParameterShape outArray)
    {
        foreach (var shape in parameters)
        {
            if (shape.RefKind == RefKind.Ref && MayBeSameVariable(shape, outArray))
            {
                return true;
            }
        }

        return false;
    }

    // !Unsafe.AreSame(ref <out array>, ref <ref array>) && ...   for each ref array the caller may have passed one variable
    // for; empty when there is none (the variable is always cleared)
    private static void AppendNotTheVariableOfRefArrays(SourceWriter writer,
        EquatableArray<KernelParameterShape> parameters, in KernelParameterShape outArray)
    {
        var first = true;
        foreach (var shape in parameters)
        {
            if (shape.RefKind == RefKind.Ref && MayBeSameVariable(shape, outArray))
            {
                writer.AppendIf(!first, " && ");
                writer.Append($"!{HostTypeNames.Unsafe}.AreSame(ref {outArray.Identifier}, ref {shape.Identifier})");
                first = false;
            }
        }
    }

    // [Unsafe.SkipInit(out <name>);] T <prior> = <name>;
    /// <summary>
    /// Keeps the value that the caller's variable of <c>out</c> array parameter <paramref name="shape"/> has when the
    /// launcher is called, which the launcher gives back when the kernel stops before it assigns the parameter. C# leaves
    /// the variable as it was until the kernel assigns it. The variable is cleared after the C# execution of the kernel
    /// (<see cref="WriteOutArrayCleared"/>), which assigns through the variable itself.
    /// </summary>
    public static void WriteOutArrayPrior(SourceWriter writer, in KernelParameterShape shape)
    {
        writer.AppendLine($"{HostTypeNames.Unsafe}.SkipInit(out {shape.Identifier});");
        writer.AppendLine(
            $"{shape.TypeName} {KernelHostNames.GetLocal(LauncherLocal.ReferencePrior, shape)} = {shape.Identifier};");
    }

    // <name> = default;   or   if (!Unsafe.AreSame(ref <name>, ref <ref array>) && ...) <name> = default;
    /// <summary>
    /// Clears the variable of <c>out</c> array parameter <paramref name="shape"/> for the native and CUDA launch, which
    /// read it as the null array that C# gives a parameter that is not assigned yet. Not when the caller passed the same
    /// variable for a <c>ref</c> array of its type (<see cref="MayShareVariableWithRef(in KernelHostModel, in KernelParameterShape)"/>).
    /// </summary>
    public static void WriteOutArrayCleared(SourceWriter writer, in KernelHostModel kernel,
        in KernelParameterShape shape)
    {
        if (!MayShareVariableWithRef(kernel, shape))
        {
            writer.AppendLine($"{shape.Identifier} = default;");
            return;
        }

        writer.Append("if ");
        using (writer.Parentheses())
        {
            AppendNotTheVariableOfRefArrays(writer, kernel.Parameters, shape);
        }

        writer.AppendLine($" {shape.Identifier} = default;");
    }

    // <name> = <prior>;   for each out array, then __gsharp_out_pending = false;
    /// <summary>
    /// Gives each <c>out</c> array parameter the value it had when the launcher was called, for the managed run of the
    /// kernel on the CPU, which assigns the caller's variable itself (<see cref="WriteOutArrayPrior"/>), and ends
    /// <see cref="WriteOutPendingTry"/>: what that run leaves in the variables is not for the launcher to undo.
    /// </summary>
    public static void WriteOutArraysRestored(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            writer.AppendLineIf(HasUnassignedSlot(shape),
                $"{shape.Identifier} = {KernelHostNames.GetLocal(LauncherLocal.ReferencePrior, shape)};");
        }

        WriteOutPendingEnd(writer, kernel);
    }

    /// <summary>Whether <paramref name="kernel"/> has an <c>out</c> array parameter that goes through a slot.</summary>
    public static bool HasUnassignedSlots(in KernelHostModel kernel) =>
        kernel.Parameters
            .AsStackEnumerable()
            .Any(static shape => HasUnassignedSlot(shape));

    // [bool __gsharp_out_pending = true; try {]   ...   [} catch (Exception) when (__gsharp_out_pending) { <name> = <prior>; throw; }]
    /// <summary>
    /// Opens the guarded part of a launcher that clears an <c>out</c> array variable (<see cref="WriteOutArrayCleared"/>):
    /// declares the flag and starts the <c>try</c> statement, and returns the scope of its block; after the scope,
    /// <see cref="WriteOutPendingCatch"/> closes the statement. Writes nothing for a kernel without such a parameter.
    /// </summary>
    /// <remarks>
    /// [WHY] C# leaves the caller's variable as it was when the callee throws before it assigned it, and the launcher has
    /// cleared the variable so that the launch reads it as no array. A failure before the kernel ran (a stream that is
    /// being captured, a module that does not compile, a device allocation) gives the variable its value back. The
    /// flag ends where the launcher gives the caller what the kernel left (<see cref="WriteOutPendingEnd"/>): from there
    /// each variable holds the kernel's result or its prior value. The cost is on the throw path only.
    /// </remarks>
    public static SourceWriterScope WriteOutPendingTry(SourceWriter writer, in KernelHostModel kernel)
    {
        var guarded = HasUnassignedSlots(kernel);
        writer.AppendLineIf(guarded, $"bool {OutPending} = true;");
        writer.AppendLineIf(guarded, "try");
        return writer.Scope(guarded ? "{" : "", guarded ? "}" : "");
    }

    /// <summary>Closes the statement that <see cref="WriteOutPendingTry"/> opened.</summary>
    public static void WriteOutPendingCatch(SourceWriter writer, in KernelHostModel kernel)
    {
        if (!HasUnassignedSlots(kernel))
        {
            return;
        }

        writer.AppendLine($"catch ({HostTypeNames.Exception}) when ({OutPending})");
        using (writer.Scope())
        {
            foreach (var shape in kernel.Parameters)
            {
                writer.AppendLineIf(HasUnassignedSlot(shape),
                    $"{shape.Identifier} = {KernelHostNames.GetLocal(LauncherLocal.ReferencePrior, shape)};");
            }

            writer.AppendLine("throw;");
        }
    }

    // __gsharp_out_pending = false;
    private static void WriteOutPendingEnd(SourceWriter writer, in KernelHostModel kernel) =>
        writer.AppendLineIf(HasUnassignedSlots(kernel), $"{OutPending} = false;");

    // if (<not the variable of a ref array>) <proxy>[0] = (IntPtr)GSharpArrayProxy.UnassignedArrayData;
    /// <summary>
    /// Marks the CUDA proxy of an <c>out</c> array argument, the one that the slot copies, as unassigned
    /// (<see cref="HasUnassignedSlot"/>). The launcher cleared the variable (null array, length 0), so only the address changes.
    /// </summary>
    public static void WriteCudaUnassignedProxy(SourceWriter writer, EquatableArray<KernelParameterShape> parameters,
        in KernelParameterShape shape, string proxy)
    {
        if (!HasUnassignedSlot(shape))
        {
            return;
        }

        if (MayShareVariableWithRef(parameters, shape))
        {
            writer.Append("if ");
            using (writer.Parentheses())
            {
                AppendNotTheVariableOfRefArrays(writer, parameters, shape);
            }

            writer.Append(" ");
        }

        writer.AppendLine($"{proxy}[0] = ({IntPtrType}){UnassignedData};");
    }

    // if (<not the variable of a ref array>) <slot> = new GSharpArrayProxy { Data = (IntPtr)UnassignedArrayData };
    private static void WriteCpuUnassignedSlots(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            if (!HasUnassignedSlot(shape))
            {
                continue;
            }

            if (MayShareVariableWithRef(kernel, shape))
            {
                writer.Append("if ");
                using (writer.Parentheses())
                {
                    AppendNotTheVariableOfRefArrays(writer, kernel.Parameters, shape);
                }

                writer.Append(" ");
            }

            writer.AppendLine(
                $"{CpuSlot(shape)} = new {ArrayProxyType} {{ Data = ({IntPtrType}){UnassignedData}, Length = 0 }};");
        }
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

    // Unsafe.AreSame(ref <name>, ref <earlier>) ? <earlier slot> : ... : <own slot>
    // [WHY] In C# an assignment through either parameter is what the other reads, so both pass one slot; the
    // comparison of the two references is the only cost, and only for parameters of one type
    private static void WriteSlotChoice(SourceWriter writer, in KernelHostModel kernel, int ordinal,
        Func<KernelParameterShape, string> slot)
    {
        var parameters = kernel.Parameters;
        var shape = parameters[ordinal];
        for (var i = 0; i < ordinal; i++)
        {
            var earlier = parameters[i];
            if (earlier.IsArrayReference && MayBeSameVariable(earlier, shape))
            {
                writer.Append(
                    $"{HostTypeNames.Unsafe}.AreSame(ref {shape.Identifier}, ref {earlier.Identifier}) ? {slot(earlier)} : ");
            }
        }

        writer.Append(slot(shape));
    }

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
    public static void WriteCudaSlotSharing(SourceWriter writer, in KernelHostModel kernel)
    {
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            if (!SharesSlot(kernel, i))
            {
                continue;
            }

            var shared = KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, kernel.Parameters[i]);
            writer.Append($"{IntPtrType} {shared} = ");
            WriteSlotChoice(writer, kernel, i, static shape => KernelHostNames.GetLocal(LauncherLocal.ReferenceSlot, shape));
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
    /// <c>Launch{Kernel}Ptr</c>, the argument it resolves to for <c>Launch{Kernel}</c>. Then throws the error of the
    /// launch (<see cref="WriteCudaFailure"/>), if there was one.
    /// </summary>
    public static void WriteCudaAssignments(SourceWriter writer, in KernelHostModel kernel, bool isDevicePtr,
        string emptyTable)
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

            WriteThrowFailure(writer, kernel);
            return;
        }

        WriteResolutions(writer, kernel, Plan(kernel), new Sources(IsCuda: true, Cpu: default, emptyTable));
    }

    // Exception? __gsharp_launch_failure = <Take...Error>;
    /// <summary>
    /// Takes the error of a CUDA launch with slots without throwing it, so that the launcher gives the caller what the
    /// kernel assigned first: <paramref name="takeCall"/> is a call of <c>LaunchErrorRecords</c> that returns it.
    /// </summary>
    public static void WriteCudaFailure(SourceWriter writer, string takeCall) =>
        writer.AppendLine($"{HostTypeNames.Exception}? {Failure} = {takeCall};");

    /// <summary>
    /// Takes the error of a native CPU launch with slots without throwing it (<see cref="WriteCudaFailure"/>).
    /// </summary>
    public static void WriteCpuFailure(SourceWriter writer, string dllPath) =>
        writer.AppendLine($"{HostTypeNames.Exception}? {Failure} = {HostTypeNames.CpuKernelLoader}.TakeNativeError({dllPath});");

    // if (__gsharp_launch_failure is not null) throw __gsharp_launch_failure;   (only a launcher with slots takes the error)
    private static void WriteThrowFailure(SourceWriter writer, in KernelHostModel kernel) =>
        writer.AppendLineIf(HasSlots(kernel), $"if ({Failure} is not null) throw {Failure};");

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

        // Only Launch: a Launch{Kernel}Ptr launcher has no out array, its proxy is a ref
        if (!copyCallerProxy)
        {
            WriteCpuUnassignedSlots(writer, kernel);
        }

        WriteCpuSlotSharing(writer, kernel);
    }

    // <slot type>* __gsharp_slot_at_<n> = Unsafe.AreSame(ref <name>, ref <earlier>) ? &<earlier slot> : &<own slot>;
    // The native call passes it for a parameter that SharesSlot, and the slot is read back through it
    private static void WriteCpuSlotSharing(SourceWriter writer, in KernelHostModel kernel)
    {
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            if (!SharesSlot(kernel, i))
            {
                continue;
            }

            var shape = kernel.Parameters[i];
            var type = shape.IsNullableValue ? $"global::System.Nullable<{ArrayProxyType}>" : ArrayProxyType;
            writer.Append($"{type}* {KernelHostNames.GetLocal(LauncherLocal.SharedReferenceSlot, shape)} = ");
            WriteSlotChoice(writer, kernel, i, static slotShape => "&" + CpuSlot(slotShape));
            writer.AppendLine(";");
        }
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

            WriteThrowFailure(writer, kernel);
            return;
        }

        WriteResolutions(writer, kernel, Plan(kernel), new Sources(IsCuda: false, Cpu: arguments));
    }

    // Where the values come from: the CUDA launcher's proxies and read-back copies, or the CPU launcher's slots and the
    // arguments of its native call
    // EmptyTable: the expression of the launch's EmptyArrayAddresses (null when it has none), which finds the empty array
    // that a kernel took from a struct field; CUDA only
    private readonly record struct Sources(bool IsCuda, CpuNativeArgumentPlan Cpu, string? EmptyTable = null);

    // <type> __gsharp_assigned_<n> = <resolution>; ... then <name> = __gsharp_assigned_<n>; for each target
    private static void WriteResolutions(SourceWriter writer, in KernelHostModel kernel,
        ImmutableArray<ArrayReferenceTarget> targets, in Sources sources)
    {
        foreach (var target in targets)
        {
            WriteResolution(writer, kernel, target, sources);
        }

        WriteOutPendingEnd(writer, kernel);
        foreach (var target in targets)
        {
            var shape = kernel.Parameters[target.Ordinal];
            writer.AppendLine($"{shape.Identifier} = {KernelHostNames.GetLocal(LauncherLocal.ReferenceValue, shape)};");
        }

        WriteThrowFailure(writer, kernel);
    }

    // <type> __gsharp_assigned_<n> = default;
    // if (<value>.Data == (IntPtr)UnassignedArrayData)                                      (an out array)
    //     __gsharp_assigned_<n> = __gsharp_launch_failure is null ? throw ArrayReferenceMatch.OutNotAssigned(..) : <prior>;
    // else if (<no value>) __gsharp_assigned_<n> = null;                                    (a Nullable)
    // else if (<value>.Data == IntPtr.Zero) __gsharp_assigned_<n> = <null value>;
    // else if (<value>.Data == <own data> && <value>.Length == <own length>) __gsharp_assigned_<n> = <name>;
    // else { int __gsharp_offset;
    //   if ((__gsharp_offset = OffsetIn(<value>, <data>, <length>, sizeof(<element>))) >= 0[ && <whole>]) __gsharp_assigned_<n> = <conversion>;
    //   ... else __gsharp_assigned_<n> = __gsharp_launch_failure is null ? throw ArrayReferenceMatch.NotAnArgument("<kernel>", "<name>") : <prior>; }
    // [WHY] A kernel that failed has assigned what it assigned before, and its error is the one the caller gets: a value
    // that no argument explains, or an out array that was never assigned, leaves the variable as it was (<prior> is the
    // value of an out array before the call, the ref array's own variable otherwise)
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
        var unchanged = HasUnassignedSlot(shape)
            ? KernelHostNames.GetLocal(LauncherLocal.ReferencePrior, shape)
            : shape.Identifier;
        if (HasUnassignedSlot(shape))
        {
            writer.AppendLine(
                $"if ({value}.Data == ({IntPtrType}){UnassignedData}) {assigned} = {Failure} is null ? " +
                $"throw {Match}.OutNotAssigned({Literal(kernel.MessageName)}, {Literal(shape.Name)}) : {unchanged};");
            writer.Append("else ");
        }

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
        writer.AppendLine($") {assigned} = {shape.Identifier};");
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
                WriteConversion(writer, argument, candidate.Conversion, value);
                writer.AppendLine(";");
                writer.Append("else ");
            }

            // [WHY] An empty array that a struct argument holds is no argument and has no region, but the launch's table
            // knows the object behind its address (#2600): the kernel assigned that array, and C# gives it to the caller
            var notFound = $"{Failure} is null ? throw {Match}.NotAnArgument({Literal(kernel.MessageName)}, " +
                $"{Literal(shape.Name)}) : {unchanged}";
            if (sources.EmptyTable is { } table && shape is { Container: ArrayContainerKind.Array, IsCudaConvertedArray: false })
            {
                var element = ConvertedArrayEmitter.GetElementTypeName(shape);
                writer.AppendLine($"{assigned} = {Match}.EmptyArrayAt<{element}>({table}, {value}) ?? ({notFound});");
            }
            else
            {
                writer.AppendLine($"{assigned} = {notFound};");
            }
        }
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
            : argument.LengthExpression);

    // The element as the kernel's memory holds it: the shadow struct of a converted element
    private static string ElementSize(in KernelParameterShape shape, bool isCuda)
    {
        var transfer = isCuda ? shape.Cuda : shape.Cpu;
        return transfer.ConvertedElementAotStructPath ?? ConvertedArrayEmitter.GetElementTypeName(shape);
    }

    private static void WriteConversion(SourceWriter writer, in KernelParameterShape argument,
        ArrayReferenceConversion conversion, string value)
    {
        var source = argument.ValueExpression;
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
                    $"new global::System.ArraySegment<{ConvertedArrayEmitter.GetElementTypeName(argument)}>({source}, {slice})");
                break;
            default:
                throw new InvalidOperationException("The array reference conversion has no emission.");
        }
    }
}
