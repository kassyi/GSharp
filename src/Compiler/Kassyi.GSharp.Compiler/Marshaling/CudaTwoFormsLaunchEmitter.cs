namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Emits dynamic two-form kernel selection and parameter marshaling for CUDA kernels with by-address in parameters.
/// </summary>
internal static class CudaTwoFormsLaunchEmitter
{
    /// <summary>
    /// Whether the kernel requires two-form emission and dynamic selection (has at least one in parameter
    /// passed by address).
    /// </summary>
    public static bool HasTwoForms(in KernelHostModel kernel) =>
        kernel.TwoFormsPlan.HasTwoForms;

    /// <summary>
    /// Emits the CudaKernelFunction fields for both the by-value and by-address forms; the caller writes them inside
    /// <see cref="KernelHostNames.FunctionsClassName"/>, hence <c>internal</c>.
    /// </summary>
    public static void WriteFunctionFields(SourceWriter writer, in KernelEmission kernel, string moduleName)
    {
        const string FunctionType = "global::Kassyi.GSharp.Runtime.Aot.CudaKernelFunction";
        var field = KernelHostNames.GetFunctionPointerFieldName(kernel.MemberKey);
        var moduleContextName = AotModuleNames.GetModuleContextName(moduleName);

        writer.Append($"internal static readonly {FunctionType} {field} = new {FunctionType}");
        using (writer.Parentheses())
        {
            writer.Append($"\"{kernel.Host.KernelName}\", ");
            writer.Append($"global::Kassyi.GSharp.Generated.{moduleContextName}.GetFatbin");
        }
        writer.AppendLine(";");

        // [WHY] Made once: a launch notes the kernel by handing over this object, so it allocates nothing
        if (kernel.Host.ReachedRecursion is { } recursion)
        {
            const string NoteType = "global::Kassyi.GSharp.Runtime.Aot.RecursionNote";
            writer.AppendLine(
                $"internal static readonly {NoteType} {KernelHostNames.GetRecursionNoteFieldName(kernel.MemberKey)} = " +
                $"new {NoteType}({SymbolDisplay.FormatLiteral(kernel.Host.MessageName, quote: true)}, " +
                $"{SymbolDisplay.FormatLiteral(recursion, quote: true)});");
        }

        if (HasTwoForms(kernel.Host))
        {
            var byAddressField = field + kernel.Host.TwoFormsPlan.ByAddressFieldSuffix;
            var byAddressKernelName = kernel.Host.TwoFormsPlan.ByAddressKernelName;
            writer.Append($"internal static readonly {FunctionType} {byAddressField} = new {FunctionType}");
            using (writer.Parentheses())
            {
                writer.Append($"\"{byAddressKernelName}\", ");
                writer.Append($"global::Kassyi.GSharp.Generated.{moduleContextName}.GetFatbin");
            }
            writer.AppendLine(";");
        }
    }

    /// <summary>
    /// Emits runtime alias checking for in parameters and dynamically selects the by-address function handle
    /// if aliased.
    /// </summary>
    public static void WriteDynamicSelection(SourceWriter writer, in KernelEmission kernel, in ArraySharingPlan plan)
    {
        var parameters = kernel.Host.Parameters;
        writer.Append("bool __gsharp_in_aliased = ");

        var first = true;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (!parameters[i].IsInReference)
            {
                continue;
            }

            if (AliasGroupEmitter.MemberTest(plan.Aliases, i) is { } test)
            {
                if (!first)
                {
                    writer.Append(" || ");
                }
                writer.Append(test);
                first = false;
            }
        }

        if (first)
        {
            writer.Append("false");
        }

        writer.AppendLine(";");
        writer.AppendLine("if (__gsharp_in_aliased)");
        using (writer.Scope())
        {
            var className = kernel.Host.ClassQualifiedName;
            var byAddressField = KernelHostNames.GetFunctionPointerFieldName(kernel.MemberKey) + kernel.Host.TwoFormsPlan.ByAddressFieldSuffix;
            writer.Append($"{GSharpInternalNames.Launcher.FunctionHandle} = ");
            writer.Append($"{KernelHostNames.GetFunctionExpression(className, byAddressField)}.Resolve");
            using (writer.Parentheses())
            {
                if (!kernel.ErrorSites.IsDefaultOrEmpty)
                {
                    writer.Append(KernelHostNames.GetErrorSitesExpression(className));
                }
            }
            writer.AppendLine(";");
        }
    }

    /// <summary>
    /// Emits dynamic marshaling for a scalar in parameter: by-value stack pointer if non-aliased,
    /// or device pointer if aliased.
    /// </summary>
    public static void WriteInScalarMarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        var valLocal = KernelHostNames.GetLocal(LauncherLocal.InValue, shape);
        writer.AppendLine($"{shape.TypeName} {valLocal} = {shape.Identifier};");
        writer.AppendLine("if (__gsharp_in_aliased)");
        using (writer.Scope())
        {
            KernelLaunchEmitter.WriteRefOrOutScalarMarshal(writer, plan, paramIndex);
        }
        writer.AppendLine("else");
        using (writer.Scope())
        {
            writer.AppendLine($"// Marshal scalar: {shape.Identifier}");
            writer.AppendLine($"{KernelLaunchEmitter.KernelParams}[{paramIndex}] = &{valLocal};");
        }
    }

    /// <summary>
    /// Emits dynamic marshaling for a custom struct in parameter: local native struct pointer if non-aliased,
    /// or device pointer if aliased.
    /// </summary>
    public static void WriteInCustomStructMarshal(
        SourceWriter writer, in ArraySharingPlan plan, int paramIndex, string native)
    {
        var shape = plan.Parameters[paramIndex];
        writer.AppendLine("if (__gsharp_in_aliased)");
        using (writer.Scope())
        {
            KernelLaunchEmitter.WriteRefOrOutStructMarshal(writer, plan, paramIndex, native);
        }
        writer.AppendLine("else");
        using (writer.Scope())
        {
            writer.AppendLine($"// Marshal scalar struct: {shape.Identifier}");
            writer.AppendLine($"{KernelLaunchEmitter.KernelParams}[{paramIndex}] = &{native};");
        }
    }
}
