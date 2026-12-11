namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Writes the shadow struct of a <c>Nullable&lt;T&gt;</c> and its marshaling methods from a
/// <see cref="NullableShadowPlan"/>, as the text of one dialect that <see cref="StructMarshalingEmitter"/> places in
/// <c>AotContexts</c>.
/// </summary>
internal static class NullableShadowEmitter
{
    private const string Host = "host";
    private const string Native = "native";
    private const string Value = "value";
    private const string Cleared = "cleared";
    private const string LaunchArrays = StructMarshalingEmitter.LaunchArraysParameter;

    // "ILaunchArrayRegions? launchArrays, IntPtr hStream = default", or "IntPtr hStream = default"
    private static void WriteLaunchArraysAndStream(SourceWriter writer, bool resolves) =>
        writer.Append(resolves
            ? $"{HostTypeNames.LaunchArrayRegions}? {LaunchArrays}, {HostTypeNames.IntPtr} hStream = default"
            : $"{HostTypeNames.IntPtr} hStream = default");

    /// <summary>
    /// The shadow struct, <c>Marshal_</c> and <c>Unmarshal_</c>, and the CPU array helpers when planned.
    /// </summary>
    /// <param name="plan">The plan of the shadow.</param>
    /// <param name="dialect">The launcher's dialect.</param>
    /// <param name="resolves">
    /// Whether the overloads of <c>Unmarshal_</c> and <c>UnmarshalArrays_</c> that take the launch's arrays follow
    /// (<see cref="HeldArrayGate"/>).
    /// </param>
    public static string Render(NullableShadowPlan plan, ITranspilerDialect dialect, bool resolves)
    {
        using var writer = new SourceWriter();
        WriteShadow(writer, plan);
        WriteMarshal(writer, plan, dialect);
        WriteUnmarshal(writer, plan, dialect, resolves: false);
        WriteUnmarshalArrays(writer, plan, dialect, resolves: false);
        if (resolves)
        {
            WriteUnmarshal(writer, plan, dialect, resolves: true);
            WriteUnmarshalArrays(writer, plan, dialect, resolves: true);
        }

        WriteAliasHeldArrays(writer, plan);
        if (plan.ArrayHelpers is { } helpers)
        {
            WriteCopyArrays(writer, plan, helpers);
            WriteHoldsArray(writer, plan, helpers);
        }

        return writer.ToString();
    }

    // [StructLayout(LayoutKind.Explicit, Size = <D>)] public unsafe partial struct <shadow>
    // { [FieldOffset(0)] public byte HasValue; [FieldOffset(<offset>)] public <value field>; }
    private static void WriteShadow(SourceWriter writer, NullableShadowPlan plan)
    {
        writer.AppendLine(
            $"[{HostTypeNames.StructLayout}({HostTypeNames.LayoutKind}.Explicit, Size = {plan.DeviceSize})]");
        writer.AppendLine($"public unsafe partial struct {plan.ShadowName}");
        using (writer.Scope())
        {
            writer.AppendLine($"[{HostTypeNames.FieldOffset}(0)]");
            writer.AppendLine("public byte HasValue;");
            writer.AppendLine($"[{HostTypeNames.FieldOffset}({plan.ValueOffset})]");
            switch (plan.ValueForm)
            {
                case NullableValueForm.Shadow:
                    writer.AppendLine($"public {plan.ValueShadowPath} Value;");
                    break;
                case NullableValueForm.Named:
                    writer.AppendLine($"public {plan.ValueTypeName} Value;");
                    break;
                case NullableValueForm.ArrayView:
                    writer.AppendLine($"public {HostTypeNames.ArrayProxy} Value;");
                    break;
                default:
                    writer.AppendLine($"public fixed byte Value[{plan.ValueSize}];");
                    break;
            }
        }

        writer.AppendLine();
    }

    // public static unsafe void Marshal_<key>(ref <T?> host, ref <shadow> native, <arrays>, IntPtr hStream = default)
    // { native = default; if (host.HasValue) { native.HasValue = 1; <T> value = host.GetValueOrDefault(); <write> } }
    private static void WriteMarshal(SourceWriter writer, NullableShadowPlan plan, ITranspilerDialect dialect)
    {
        writer.Append($"public static unsafe void {plan.MarshalMethodName}");
        using (writer.Parentheses())
        {
            writer.Append($"ref {plan.NullableTypeName} {Host}, ref {plan.ShadowPath} {Native}, ");
            writer.Append($"{plan.ArraysParameterType} {plan.ArraysParameter}, ");
            writer.Append($"{HostTypeNames.IntPtr} hStream = default");
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            // [WHY] The native value may be a reused ArrayPool shadow: a null value must read as HasValue false
            writer.AppendLine($"{Native} = default;");
            writer.AppendLine($"if ({Host}.HasValue)");
            using (writer.Scope())
            {
                writer.AppendLine($"{Native}.HasValue = 1;");
                writer.AppendLine($"{plan.ValueTypeName} {Value} = {Host}.GetValueOrDefault();");
                WriteValueToNative(writer, plan, dialect);
            }
        }

        writer.AppendLine();
    }

    // <value> is written to native.Value by the form of the value: its Marshal_, a copy, the array view, or the bytes
    private static void WriteValueToNative(SourceWriter writer, NullableShadowPlan plan, ITranspilerDialect dialect)
    {
        switch (plan.ValueForm)
        {
            case NullableValueForm.Shadow:
                writer.Append($"{plan.ValueMarshalMethodName}(ref {Value}, ref {Native}.Value, ");
                writer.AppendLine($"{plan.ArraysParameter}, hStream);");
                break;
            case NullableValueForm.Named:
                writer.AppendLine($"{Native}.Value = {Value};");
                break;
            case NullableValueForm.ArrayView:
                ArrayViewFieldEmitter.WriteMarshal(writer, GetArrayValue(plan), Value, $"{Native}.Value", dialect);
                break;
            default:
                writer.AppendLine($"fixed (byte* pField = {Native}.Value)");
                using (writer.Scope())
                {
                    writer.AppendLine($"*(({plan.ValueTypeName}*)pField) = {Value};");
                }

                break;
        }
    }

    // public static unsafe void Unmarshal_<key>(ref <T?> host, ref <shadow> native, [ILaunchArrayRegions? launchArrays, ]IntPtr hStream = default)
    // { if (native.HasValue == 0) { [<the value's arrays come back>] host = null; return; }
    //   <T> value = host.GetValueOrDefault(); <read>; host = value; }
    // [WHY] The value starts from the host's, so the arrays that its fields hold stay the same objects and Unmarshal_
    // of the value copies the device's writes back into them
    private static void WriteUnmarshal(SourceWriter writer, NullableShadowPlan plan, ITranspilerDialect dialect,
        bool resolves)
    {
        writer.Append($"public static unsafe void {plan.UnmarshalMethodName}");
        using (writer.Parentheses())
        {
            writer.Append($"ref {plan.NullableTypeName} {Host}, ref {plan.ShadowPath} {Native}, ");
            WriteLaunchArraysAndStream(writer, resolves);
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine($"if ({Native}.HasValue == 0)");
            using (writer.Scope())
            {
                WriteClearedValueArrays(writer, plan, resolves);
                writer.AppendLine($"{Host} = null;");
                writer.AppendLine("return;");
            }

            writer.AppendLine($"{plan.ValueTypeName} {Value} = {Host}.GetValueOrDefault();");
            WriteValueFromNative(writer, plan, dialect, resolves);
            writer.AppendLine($"{Host} = {Value};");
        }

        writer.AppendLine();
    }

    // if (host.HasValue) { <T> cleared = host.GetValueOrDefault(); UnmarshalArrays_<T>(in cleared, ref native.Value, launchArrays, hStream); }
    // [WHY] The kernel may write the elements of an array the value holds and then set the Nullable to null: the arrays
    // are still the caller's, so their elements come back before the value goes. The launch's arrays find the data each
    // array had at the launch (HeldArrayResolution.DataBefore), as the cleared native value may no longer name it
    private static void WriteClearedValueArrays(SourceWriter writer, NullableShadowPlan plan, bool resolves)
    {
        if (!resolves || plan.ValueForm != NullableValueForm.Shadow ||
            plan.ValueUnmarshalArraysMethodName is not { } valueArrays)
        {
            return;
        }

        writer.AppendLine($"if ({Host}.HasValue)");
        using (writer.Scope())
        {
            // [WHY] A name of its own: C# rejects a nested local named as the value the method declares after it
            writer.AppendLine($"{plan.ValueTypeName} {Cleared} = {Host}.GetValueOrDefault();");
            writer.AppendLine($"{valueArrays}(in {Cleared}, ref {Native}.Value, {StructMarshalingEmitter.UnmarshalTail(resolves)});");
        }
    }

    // public static unsafe void UnmarshalArrays_<key>(in <T?> host, ref <shadow> native, [ILaunchArrayRegions? launchArrays, ]IntPtr hStream = default)
    // { if (!host.HasValue || native.HasValue == 0) return;
    //   <T> value = host.GetValueOrDefault(); <read arrays>; }
    private static void WriteUnmarshalArrays(SourceWriter writer, NullableShadowPlan plan, ITranspilerDialect dialect,
        bool resolves)
    {
        if (plan.UnmarshalArraysMethodName is not { } methodName)
        {
            return;
        }

        writer.Append($"public static unsafe void {methodName}");
        using (writer.Parentheses())
        {
            writer.Append($"in {plan.NullableTypeName} {Host}, ref {plan.ShadowPath} {Native}, ");
            WriteLaunchArraysAndStream(writer, resolves);
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine($"if (!{Host}.HasValue || {Native}.HasValue == 0)");
            using (writer.Scope())
            {
                writer.AppendLine("return;");
            }

            writer.AppendLine($"{plan.ValueTypeName} {Value} = {Host}.GetValueOrDefault();");
            if (plan.ValueForm == NullableValueForm.Shadow)
            {
                writer.AppendLine($"{plan.ValueUnmarshalArraysMethodName}(in {Value}, ref {Native}.Value, {StructMarshalingEmitter.UnmarshalTail(resolves)});");
            }
            else if (plan.ValueForm == NullableValueForm.ArrayView)
            {
                ArrayViewFieldEmitter.WriteUnmarshal(writer, GetArrayValue(plan), Value, $"{Native}.Value", dialect,
                    resolves);
            }
        }

        writer.AppendLine();
    }

    // <value> is read from native.Value by the form of the value: its Unmarshal_, a copy, the array view, or the bytes
    private static void WriteValueFromNative(SourceWriter writer, NullableShadowPlan plan, ITranspilerDialect dialect,
        bool resolves)
    {
        switch (plan.ValueForm)
        {
            case NullableValueForm.Shadow:
                writer.AppendLine($"{plan.ValueUnmarshalMethodName}(ref {Value}, ref {Native}.Value, {StructMarshalingEmitter.UnmarshalTail(resolves)});");
                break;
            case NullableValueForm.Named:
                writer.AppendLine($"{Value} = {Native}.Value;");
                break;
            case NullableValueForm.ArrayView:
                ArrayViewFieldEmitter.WriteUnmarshal(writer, GetArrayValue(plan), Value, $"{Native}.Value", dialect,
                    resolves);
                break;
            default:
                writer.AppendLine($"fixed (byte* pField = {Native}.Value)");
                using (writer.Scope())
                {
                    writer.AppendLine($"{Value} = *(({plan.ValueTypeName}*)pField);");
                }

                break;
        }
    }

    // public static void CopyArrays_<key>(ref <T?> host, HostArrayCopies copies)
    // { if (host.HasValue) { <T> value = host.GetValueOrDefault(); CopyArrays_<T>(ref value, copies); host = value; } }
    private static void WriteCopyArrays(SourceWriter writer, NullableShadowPlan plan, NullableArrayHelpers helpers)
    {
        const string Copies = StructArrayHelperEmitter.CopiesParameter;
        writer.Append($"public static void {helpers.CopyArraysMethodName}");
        using (writer.Parentheses())
        {
            writer.Append($"ref {plan.NullableTypeName} {Host}, ");
            writer.Append($"{StructArrayHelperEmitter.HostArrayCopiesType} {Copies}");
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine($"if ({Host}.HasValue)");
            using (writer.Scope())
            {
                writer.AppendLine($"{plan.ValueTypeName} {Value} = {Host}.GetValueOrDefault();");
                if (plan.ArrayValue is { } view)
                {
                    ArrayViewFieldEmitter.WriteCopyArrays(writer, view, Value);
                }
                else
                {
                    writer.AppendLine($"{helpers.ValueCopyArraysMethodName}(ref {Value}, {Copies});");
                }

                writer.AppendLine($"{Host} = {Value};");
            }
        }

        writer.AppendLine();
    }

    // public static void AliasHeldArrays_<key>(ref <T?> host, HostAliasHeldArrays held)
    // { if (host.HasValue) { var value = host.GetValueOrDefault(); AliasHeldArrays_<T>(ref value, held); } }
    // [WHY] The arrays of the copy are the arrays of the nullable, so the comparison sees the same memory (#1849)
    private static void WriteAliasHeldArrays(SourceWriter writer, NullableShadowPlan plan)
    {
        if (plan.HeldArrays is not { } held)
        {
            return;
        }

        writer.Append($"public static void {held.MethodName}");
        using (writer.Parentheses())
        {
            writer.Append($"ref {plan.NullableTypeName} {Host}, ");
            writer.Append($"{StructArrayHelperEmitter.HeldArraysType} {StructArrayHelperEmitter.HeldParameter}");
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine($"if ({Host}.HasValue)");
            using (writer.Scope())
            {
                writer.AppendLine($"var {Value} = {Host}.GetValueOrDefault();");
                WriteHeldValue(writer, Value, held.Value, depth: 0, isReadOnly: false);
            }
        }

        writer.AppendLine();
    }

    private static void WriteHeldValue(SourceWriter writer, string value, NullableHeldValue heldValue, int depth,
        bool isReadOnly)
    {
        const string Held = StructArrayHelperEmitter.HeldParameter;
        switch (heldValue)
        {
            case NullableHeldArray array:
            {
                var converted = array.ElementIsConverted ? "true" : "false";
                var cuda = StructArrayHelperEmitter.CudaAlignmentArgument(
                    array.ElementAlignment, array.ElementCudaAlignment);
                writer.AppendLine($"if ({value} != null)");
                using (writer.Scope())
                {
                    writer.AppendLine($"{Held}.Add({value}, {array.ElementAlignment}, 0, {converted}{cuda});");
                    if (array.Element is { } element)
                    {
                        var indexVar = depth == 0 ? "i" : $"i{depth}";
                        writer.AppendLine($"for (int {indexVar} = 0; {indexVar} < {value}.Length; {indexVar}++)");
                        using (writer.Scope())
                        {
                            WriteHeldValue(writer, $"{value}[{indexVar}]", element, depth + 1, isReadOnly: false);
                        }
                    }
                }

                break;
            }
            case NullableHeldView viewPlan:
            {
                var view = viewPlan.View;
                var writable = view.IsReadOnly ? "false" : "true";
                var converted = viewPlan.ElementIsConverted ? "true" : "false";
                var typedArray = view.RequiresTypedArray ? ", true" : "";
                var cuda = StructArrayHelperEmitter.CudaAlignmentArgument(
                    viewPlan.ElementAlignment, viewPlan.ElementCudaAlignment);
                writer.AppendLine(
                    $"{Held}.AddView<{view.ElementTypeName}>(" +
                    $"{view.MemoryExpression(value)}, {writable}, {viewPlan.ElementAlignment}, 0, " +
                    $"{converted}{typedArray}{cuda});");
                if (viewPlan.Element is { } element)
                {
                    using (writer.Scope())
                    {
                        var spanVar = depth == 0 ? "span" : $"span{depth}";
                        var indexVar = depth == 0 ? "i" : $"i{depth}";
                        writer.AppendLine($"{view.SpanTypeName} {spanVar} = {view.SpanExpression(value)};");
                        writer.AppendLine($"for (int {indexVar} = 0; {indexVar} < {spanVar}.Length; {indexVar}++)");
                        using (writer.Scope())
                        {
                            WriteHeldValue(writer, $"{spanVar}[{indexVar}]", element, depth + 1, view.IsReadOnly);
                        }
                    }
                }

                break;
            }
            case NullableHeldMethod method:
            {
                var elementRef = isReadOnly
                    ? $"{HostTypeNames.Unsafe}.AsRef(in {value})"
                    : value;
                writer.AppendLine($"{method.MethodName}(ref {elementRef}, {Held});");
                break;
            }
        }
    }

    // public static bool HoldsArray_<key>(<T?> host, object array)
    // { return host.HasValue && HoldsArray_<T>(host.GetValueOrDefault(), array); }
    // public static bool HoldsArray_<key>(ReadOnlySpan<<T?>> items, object array)
    // { for (...) { if (HoldsArray_<key>(items[i], array)) { return true; } } return false; }
    private static void WriteHoldsArray(SourceWriter writer, NullableShadowPlan plan, NullableArrayHelpers helpers)
    {
        if (helpers.HoldsArrayMethodName is null)
        {
            return;
        }

        writer.Append($"public static bool {helpers.HoldsArrayMethodName}");
        using (writer.Parentheses())
        {
            writer.Append($"{plan.NullableTypeName} {Host}, object array");
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine(
                $"return {Host}.HasValue && {helpers.ValueHoldsArrayMethodName}({Host}.GetValueOrDefault(), array);");
        }

        writer.AppendLine();
        WriteHoldsArrayItems(writer, plan, helpers.HoldsArrayMethodName);
    }

    // public static bool HoldsArray_<key>(ReadOnlySpan<<T?>> items, object array)
    private static void WriteHoldsArrayItems(SourceWriter writer, NullableShadowPlan plan, string methodName)
    {
        writer.Append($"public static bool {methodName}");
        using (writer.Parentheses())
        {
            writer.Append($"{HostTypeNames.ReadOnlySpan}<{plan.NullableTypeName}> items, object array");
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine("for (int i = 0; i < items.Length; i++)");
            using (writer.Scope())
            {
                writer.AppendLine($"if ({methodName}(items[i], array))");
                using (writer.Scope())
                {
                    writer.AppendLine("return true;");
                }
            }

            writer.AppendLine("return false;");
        }

        writer.AppendLine();
    }

    private static ArrayFieldView GetArrayValue(NullableShadowPlan plan) =>
        plan.ArrayValue ?? throw new InvalidOperationException($"'{plan.NullableTypeName}' has no array-like value.");
}
