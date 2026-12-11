using Kassyi.GSharp.Compiler.Models;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>Generates host-side C# wrapper classes that load and invoke GPU kernels.</summary>
internal static class WrapperEmitter
{
    // CS0162 = Lowered state machines emit statements or 'goto case' transitions immediately after unconditional throw or goto
    // CS0164 = Lowered state machines preserve user labels (e.g. sync:) or synthesized branch targets (__gsharp_sg_next_<n>) that no jump targets
    // CS0219 = Lowered state machines declare locals (e.g. int unused = 0) that are assigned but never read
    // CS0649 = Internal frame fields are populated by the runtime rather than C# assignment
    // CS1718 = Lowered switch/pattern dispatch performs __gsharp_switch_temp_<n> != __gsharp_switch_temp_<n> self-comparisons for NaN detection
    private const string GeneratedCSharpWarningSuppressions =
        "#pragma warning disable CS0162, CS0164, CS0219, CS0649, CS1718";

    // namespace <namespace> { <outer partial declarations> <accessibility> partial <keyword> <name>, without the
    // namespace for the global namespace. The generated part must declare the accessibility of the user's part, or the
    // compiler reports CS0262, and its kind (class, record), or CS0261. Each outer declaration gets its warmup relays
    // (CUDA only).
    private static void WriteClassDeclaration(SourceWriter writer, in HostClassHeader header,
        EquatableArray<WarmupRelay> relays = default)
    {
        if (!header.IsGlobalNamespace)
        {
            writer.AppendLine($"namespace {header.Namespace}");
            writer.AppendLine("{");
        }

        // A nested class is written inside partial declarations of the types that contain it
        for (var i = 0; i < header.OuterDeclarations.Length; i++)
        {
            writer.AppendLine(header.OuterDeclarations[i]);
            writer.AppendLine("{");
            CudaHostLaunchEmitter.WriteWarmupRelays(writer, relays, i);
        }

        writer.AppendLine($"{header.Accessibility} partial {header.Keyword} {header.Name}");
    }

    private static void CloseClassDeclaration(SourceWriter writer, in HostClassHeader header)
    {
        for (var i = 0; i < header.OuterDeclarations.Length; i++)
        {
            writer.AppendLine("}");
        }

        writer.AppendLineIf(!header.IsGlobalNamespace, "}");
    }

    /// <summary>The assembly of StackLinq, whose namespace the generated managed code imports when it is referenced.</summary>
    public const string StackLinqAssemblyName = "Kassyi.ZeroAlloc.Linq";

    /// <summary>
    /// Emits the managed state machines and frames of the device functions in <paramref name="header"/>'s class that
    /// may suspend, as a part of that partial class.
    /// </summary>
    /// <param name="header">The class.</param>
    /// <param name="sources">The state machines.</param>
    /// <param name="referencesStackLinq">
    /// Whether the compilation references StackLinq; a library without kernels need not (its state machines are emitted
    /// for other assemblies, cross-assembly-device-code.md §3.7).
    /// </param>
    public static string GenerateDeviceStateMachines(in HostClassHeader header, IEnumerable<string> sources,
        bool referencesStackLinq)
    {
        // [WHY] The frames assign every field before the lowering reads it, which the nullable analysis cannot see
        // (CS8618, CS8601, CS8604 in every library that exports its device code); the annotations of the user's types
        // stay valid
        var writer = new SourceWriter();
        writer.AppendGeneratedFileHeader(enableNullable: false);
        WriteDefinedSymbols(writer, header);
        // #nullable enable annotations = Preserves user type annotations without emitting warnings for unassigned generated fields
        writer.AppendLine("#nullable enable annotations");
        writer.AppendLine($"""
            using System;
            using global::Kassyi.GSharp.Core;
            using static {ManagedNames.Context};
            """);
        writer.AppendLineIf(referencesStackLinq, "using global::Kassyi.ZeroAlloc.Linq;");
        writer.AppendLine(GeneratedCSharpWarningSuppressions);
        writer.AppendLine();

        WriteClassDeclaration(writer, header);
        using (writer.Scope())
        {
            foreach (var source in sources)
            {
                writer.AppendLine(source);
            }
        }

        CloseClassDeclaration(writer, header);
        return writer.ToString();
    }

    // #define <symbol> for each symbol that the user's files of the class define and the kept [Conditional] calls
    // of the copied bodies need; before the first token of the file, as C# requires (CS1032)
    private static void WriteDefinedSymbols(SourceWriter writer, in HostClassHeader header)
    {
        foreach (var symbol in header.DefinedSymbols)
        {
            writer.AppendLine($"#define {symbol}");
        }
    }

    /// <summary>Emits the wrapper source of one kernel class.</summary>
    /// <param name="model">The kernels of the class.</param>
    /// <param name="config">The generator options.</param>
    /// <param name="moduleName">The module name of the assembly that declares the kernels.</param>
    public static string GenerateKernelExtensions(in KernelClassModel model, GeneratorConfig config, string moduleName)
    {
        var writer = new SourceWriter();
        writer.AppendGeneratedFileHeader(enableNullable: false);
        WriteDefinedSymbols(writer, model.Class);
        // #nullable enable annotations = Preserves user type annotations without emitting warnings for unassigned generated fields
        writer.AppendLine("#nullable enable annotations");
        writer.AppendLine($"""
            using System;
            #pragma warning disable RS1035 // Do not use APIs banned for analyzers
            #pragma warning disable RS1016
            #pragma warning disable RS1034
            using System.Text;
            using System.Runtime.InteropServices;
            using global::Kassyi.GSharp.Core;
            using global::Kassyi.GSharp.Runtime.Interop;
            using static {ManagedNames.Context};
            using global::Kassyi.ZeroAlloc.Linq;
            """);
        if (!config.IsCuda && !model.OmitsClassMembers &&
            model.Kernels.AsStackEnumerable().Any(static kernel => kernel.HasLaunchers))
        {
            CpuHostLaunchEmitter.WriteModuleContextAlias(writer, moduleName);
        }

        writer.AppendLine(GeneratedCSharpWarningSuppressions);

        writer.AppendLine();

        WriteClassDeclaration(writer, model.Class, config.IsCuda ? model.WarmupRelays : default);
        if (model.OmitsClassMembers)
        {
            // GSH0059: a kernel is named like a member of every kernel class; the class gets an empty part
            writer.AppendLine("{}");
        }
        else
        {
            using (writer.Scope())
            {
                WriteClassMembers(writer, model, config, moduleName);
            }
        }

        CloseClassDeclaration(writer, model.Class);
        return writer.ToString();
    }

    /// <summary>
    /// Whether the class gets the launchers of <paramref name="kernel"/>: not when the analyzer reports the overload
    /// or reserved launch parameter name (GSH0059 / GSH0106; the wrappers would not compile) or the field type that the
    /// launcher cannot name (GSH0108; the launcher then only throws).
    /// </summary>
    internal static bool GetsLauncher(in KernelEmission kernel) =>
        !kernel.IsIndistinguishable && !kernel.Host.HasReservedLaunchParameterName &&
        kernel.Host.LauncherUnavailableReason is null;

    // The root class with the error site table and the function fields (CUDA), AotContexts and the host members of each kernel
    private static void WriteClassMembers(SourceWriter writer, in KernelClassModel model, GeneratorConfig config,
        string moduleName)
    {
        var hasFunctions = config.IsCuda && CudaHostLaunchEmitter.HasFunctionFields(model.Kernels);
        if (!model.ErrorSites.IsDefaultOrEmpty || hasFunctions)
        {
            using (KernelHostNames.OpenRoot(writer))
            {
                WriteErrorSiteTableField(writer, model.ErrorSites);
                if (hasFunctions)
                {
                    CudaHostLaunchEmitter.WriteFunctionHolder(writer, model.Kernels, moduleName);
                }
            }
        }

        writer.AppendGeneratedCodeAttributes();
        var aotContexts = GeneratedMemberAccessibility.ToKeyword(model.AotContextsAccessibility);
        writer.AppendLine($"{aotContexts} static partial class {AotHostNames.AotContextsClassName}");
        using (writer.Scope())
        {
            StructMarshalingEmitter.WriteStructMarshaling(writer, model.Structs, config.IsCuda);
        }

        foreach (var kernel in model.Kernels)
        {
            // GSH0059 / GSH0106: the analyzer reports the overload or reserved launch parameter name; its wrappers
            // would not compile
            if (kernel.IsIndistinguishable || kernel.Host.HasReservedLaunchParameterName)
            {
                continue;
            }

            // GSH0108: the analyzer reports the field type the launcher cannot name; a launcher that throws keeps
            // the callers compiling, so that the build shows GSH0108 rather than errors in generated code
            var accessibilities = model.GetLauncherAccessibilities(kernel);
            if (kernel.Host.LauncherUnavailableReason is { } reason)
            {
                WriteUnavailableLaunchMethod(writer, kernel, accessibilities.Launcher, reason);
                continue;
            }

            WriteKernelSource(writer, kernel, config);

            if (config.IsCuda)
            {
                CudaHostLaunchEmitter.WriteKernelMembers(writer, kernel, accessibilities, config.IsCheckedBuild,
                    config.TargetLimits);
            }
            else
            {
                CpuHostLaunchEmitter.WriteKernelMembers(writer, kernel, accessibilities,
                    config.TargetLimits, config.ManagedBarrierModel);
            }
        }
    }

    // public static unsafe <return> Launch<Name>(<parameters>, <launch options>)
    // { throw new NotSupportedException("<reason>"); }
    private static void WriteUnavailableLaunchMethod(SourceWriter writer, in KernelEmission kernel,
        Accessibility accessibility, string reason)
    {
        WriteLaunchMethodSignature(writer, kernel, isDevicePtr: false, accessibility);
        using (writer.Scope())
        {
            NativeApi.ModuleKernelLaunchEmitter.EmitUnavailableBody(writer, reason);
        }
    }

    private static void WriteKernelSource(SourceWriter writer, in KernelEmission kernel, GeneratorConfig config)
    {
        if (!config.EmitSource)
        {
            return;
        }

        var key = kernel.MemberKey;
        writer.Append($"public const string {KernelHostNames.GetSourceConstantName(key)} = @\"");
        writer.AppendVerbatimLiteral(kernel.GetSource(config.IsCuda));
        writer.AppendLine("\";");
        writer.AppendLine();
    }

    internal static void WriteLaunchMethodSignature(SourceWriter writer, in KernelEmission kernel, bool isDevicePtr,
        Accessibility accessibility)
    {
        writer.AppendGeneratedCodeAttributes();
        writer.Append($"{GeneratedMemberAccessibility.ToKeyword(accessibility)} static unsafe ");
        WriteLaunchReturnType(writer, kernel.Host);
        writer.Append(isDevicePtr
            ? KernelHostNames.GetPointerLaunchName(kernel)
            : KernelHostNames.GetLaunchName(kernel.Host));

        using (writer.Parentheses())
        {
            foreach (var p in kernel.Host.Parameters)
            {
                LauncherSignatures
                    .GetParameter(p, isDevicePtr ? LauncherKind.Pointer : LauncherKind.Managed)
                    .WriteTo(writer, p.Identifier);
                writer.Append(", ");
            }

            writer.Append(LaunchOptionParameters);
        }

        writer.AppendLine();
    }

    internal static string LaunchOptionParameters => KernelHostNames.LaunchOptionParameters;

    internal static void WriteLaunchReturnType(SourceWriter writer, in KernelHostModel kernel)
    {
        if (kernel.ReturnTypeName is { } returnType)
        {
            writer.Append($"{returnType}[] ");
        }
        else
        {
            writer.Append("void ");
        }
    }

    // private static bool __gsharp_layout_checked_<key>; for a kernel with layout guards
    internal static void WriteLayoutCheckedField(SourceWriter writer, EquatableArray<StructLayoutGuard> guards,
        string memberKey) =>
        writer.AppendLineIf(guards.Length > 0, $"private static bool {KernelHostNames.GetLayoutCheckedFieldName(memberKey)};");

    // if (!s_layoutChecked_<key>) {
    //   For each block-copied struct:
    //   if (Unsafe.SizeOf<S>() != <predicted host size>) LayoutGuard.ThrowSizeMismatch(...);
    //   { S __gsharp_layout_probe = default;
    //     if (Unsafe.ByteOffset(ref Unsafe.As<S, byte>(ref probe), ref Unsafe.As<F, byte>(ref Unsafe.AsRef(in probe.f)))
    //         != <predicted offset>) LayoutGuard.ThrowFieldOffsetMismatch(...); ... }
    //   s_layoutChecked_<key> = true; }
    // [WHY] The CLR layout of a type does not change within a process, so the checks run until one launch passes them;
    // a guard that throws leaves the flag unset. Two first launches that race only run the checks twice.
    internal static void WriteLayoutGuards(SourceWriter writer, EquatableArray<StructLayoutGuard> guards,
        string memberKey)
    {
        if (guards.Length == 0)
        {
            return;
        }

        const string Unsafe = HostTypeNames.Unsafe;
        const string Probe = GSharpInternalNames.Launcher.LayoutProbe;
        var layoutChecked = KernelHostNames.GetLayoutCheckedFieldName(memberKey);
        writer.AppendLine($"if (!{layoutChecked})");
        using (writer.Scope())
        {
            foreach (var guard in guards)
            {
                writer.AppendLine(
                    $"if ({Unsafe}.SizeOf<{guard.FullyQualifiedTypeName}>() != {guard.ExpectedSize}) " +
                    $"global::Kassyi.GSharp.Runtime.Interop.LayoutGuard.ThrowSizeMismatch(\"{guard.DisplayTypeName}\", {guard.ExpectedSize}, " +
                    $"{Unsafe}.SizeOf<{guard.FullyQualifiedTypeName}>());");
                if (guard.Fields.Length == 0)
                {
                    continue;
                }

                using (writer.Scope())
                {
                    writer.AppendLine($"{guard.FullyQualifiedTypeName} {Probe} = default;");
                    foreach (var field in guard.Fields)
                    {
                        var offset =
                            $"{Unsafe}.ByteOffset(ref {Unsafe}.As<{guard.FullyQualifiedTypeName}, byte>(ref {Probe}), " +
                            $"ref {Unsafe}.As<{field.FullyQualifiedTypeName}, byte>(ref {Unsafe}.AsRef(in {Probe}.{field.Name})))";
                        writer.AppendLine(
                            $"if ({offset} != {field.ExpectedOffset}) " +
                            $"global::Kassyi.GSharp.Runtime.Interop.LayoutGuard.ThrowFieldOffsetMismatch(\"{guard.DisplayTypeName}\", " +
                            $"\"{field.Name}\", {field.ExpectedOffset}, (long){offset});");
                    }
                }
            }

            writer.AppendLine($"{layoutChecked} = true;");
        }
    }

    // Unsafe.SkipInit(out <name>);   for each out parameter that is not an array
    // <name> = default;   instead, for an out struct that holds arrays and that the launcher does not compare, and for an
    // out array, whose null array the launcher passes in the slot the kernel assigns (ArrayReferenceWriteBack)
    // Unsafe.SkipInit(out <name>); if (!Unsafe.AreSame(ref <name>, ref <ref array>) && ...) <name> = default;
    //                     for an out array beside ref arrays of its type, which the caller may have passed its variable,
    //                     or beside a ref struct whose field the caller may have passed (<struct>.<path>)
    // [WHY] The launcher must assign its out parameters before it returns, and the launch assigns them when it ends.
    // Writing default at the start would clear the caller's variable before the kernel reads it through a ref or in
    // parameter that refers to the same variable, which C# reads as it was. An out struct that holds arrays is also
    // marshaled from the caller's value, which would copy the caller's arrays, so it is cleared unless another
    // argument may refer to it (a candidate of the aliasing plan, cleared after the comparison when none does)
    internal static void WriteOutParametersAssigned(SourceWriter writer, in KernelHostModel kernel,
        in LaunchAliasPlan aliases) =>
        WriteOutParameters(writer, kernel, aliases, skip: true, clear: true);

    // Unsafe.SkipInit(out <name>);   for each out parameter, at the start of a launcher that clears them later
    // (WriteOutParametersCleared)
    // [WHY] The CUDA launcher of a kernel with a ref / out array slot rejects a stream that is being captured into a
    // CUDA graph (ArrayReferenceWriteBack.WriteCudaCaptureCheck): a rejected launch leaves the caller's variables as they
    // were, as a call that was never made would. The C# execution assigns them through the kernel's own body.
    internal static void WriteOutParametersSkipped(SourceWriter writer, in KernelHostModel kernel,
        in LaunchAliasPlan aliases) =>
        WriteOutParameters(writer, kernel, aliases, skip: true, clear: false);

    // The clearing lines of WriteOutParametersAssigned alone, after WriteOutParametersSkipped
    internal static void WriteOutParametersCleared(SourceWriter writer, in KernelHostModel kernel,
        in LaunchAliasPlan aliases) =>
        WriteOutParameters(writer, kernel, aliases, skip: false, clear: true);

    // skip: the SkipInit lines; clear: the lines that write default, which replace the SkipInit of their parameter when
    // both are written
    private static void WriteOutParameters(SourceWriter writer, in KernelHostModel kernel, in LaunchAliasPlan aliases,
        bool skip, bool clear)
    {
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            var p = kernel.Parameters[i];
            if (p.RefKind is not RefKind.Out)
            {
                continue;
            }

            var skipInit = $"{HostTypeNames.Unsafe}.SkipInit(out {p.Identifier});";
            if (p.IsArray && (HasRefArrayOfItsVariable(kernel, p) || p.StructFieldAliases.Length > 0))
            {
                writer.AppendLineIf(skip, skipInit);
                if (clear)
                {
                    WriteOutArrayClearedUnlessShared(writer, kernel, p);
                }

                continue;
            }

            if ((p.HasArrayFields && aliases.MemberIndexOf(i) < 0) || p.IsArray)
            {
                writer.AppendLineIf(clear, $"{p.Identifier} = default;");
                writer.AppendLineIf(skip && !clear, skipInit);
            }
            else
            {
                writer.AppendLineIf(skip, skipInit);
            }
        }
    }

    // A ref array parameter that the caller may have passed the variable of the out array for
    private static bool HasRefArrayOfItsVariable(in KernelHostModel kernel, KernelParameterShape outArray) =>
        kernel.Parameters
            .AsStackEnumerable()
            .Any(outArray, static (shape, o) => shape.RefKind == RefKind.Ref &&
                ArrayReferenceWriteBack.MayBeSameVariable(shape, o));

    // [WHY] The kernel reads the caller's array through the ref parameter until it assigns the out one, so the variable
    // keeps it when the two are one; the launchers then pass the two one slot (ArrayReferenceWriteBack.SharesSlot)
    private static void WriteOutArrayClearedUnlessShared(SourceWriter writer, in KernelHostModel kernel,
        in KernelParameterShape outArray)
    {
        writer.Append("if ");
        using (writer.Parentheses())
        {
            var first = true;
            foreach (var alias in outArray.StructFieldAliases)
            {
                writer.AppendIf(!first, " && ");
                writer.Append(
                    $"!{HostTypeNames.Unsafe}.AreSame(ref {outArray.Identifier}, ref {kernel.Parameters[alias.StructOrdinal].Identifier}.{alias.Path})");
                first = false;
            }

            foreach (var shape in kernel.Parameters)
            {
                if (shape.RefKind == RefKind.Ref && ArrayReferenceWriteBack.MayBeSameVariable(shape, outArray))
                {
                    writer.AppendIf(!first, " && ");
                    writer.Append($"!{HostTypeNames.Unsafe}.AreSame(ref {outArray.Identifier}, ref {shape.Identifier})");
                    first = false;
                }
            }
        }

        writer.AppendLine($" {outArray.Identifier} = default;");
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    /// <summary>
    /// Emits the checks of the <c>GSharpArrayProxy</c> arguments of the <c>Launch{Kernel}Ptr</c> launcher, one
    /// <c>GSharpArrayProxy.ThrowIfInvalid</c> call each: a proxy with a negative length, or with no data and a length
    /// other than 0, describes no array and is rejected. Any other
    /// proxy is passed as it is: <c>Data == 0</c> is a null array, and an empty array has a non-null <c>Data</c>
    /// (<c>GSharpArrayProxy.EmptyArrayData</c>). One proxy variable passed for two <c>ref</c> / <c>out</c> array
    /// parameters of different types is rejected as well (<see cref="ArrayReferenceWriteBack.WritePointerProxyAliasChecks"/>).
    /// </summary>
    internal static void WritePointerArrayArgumentChecks(SourceWriter writer, in KernelHostModel kernel)
    {
        foreach (var shape in kernel.Parameters)
        {
            if (!PointerLaunchPlan.IsProxy(PointerLaunchPlan.Classify(shape)))
            {
                continue;
            }

            var proxy = PointerLaunchPlan.GetProxyExpression(shape);
            writer.AppendLine($"{HostTypeNames.ArrayProxy}.ThrowIfInvalid({proxy}, {Literal(shape.Name)});");
        }

        ArrayReferenceWriteBack.WritePointerProxyAliasChecks(writer, kernel);
    }

    private static void WriteErrorSiteTableField(SourceWriter writer, EquatableArray<ErrorSiteEntry> errorSites)
    {
        if (errorSites.IsDefaultOrEmpty)
        {
            
            return;
        }

        // [WHY] A class of its own, not a field of the user's class: C# runs the static field initializers of a partial
        // type in syntax tree order and the generated tree comes after the user's, so a static initializer of the
        // user's that calls a launcher would read a null table. A nested class without a static constructor is
        // initialized when its field is first read (ECMA-335 II.10.5.3.2, beforefieldinit), by an initializer that
        // names nothing of the outer class.
        const string ErrorSiteType = "global::Kassyi.GSharp.Runtime.Aot.GSharpErrorSite";
        writer.AppendLine($"internal static class {KernelHostNames.ErrorSitesClassName}");
        using (writer.Scope())
        {
            writer.AppendLine(
                $"internal static readonly {ErrorSiteType}[] {KernelHostNames.ErrorSitesFieldName} = " +
                $"new {ErrorSiteType}[]");
            writer.AppendLine("{");
            foreach (var site in errorSites)
            {
                var fileLit = Literal(site.File);
                var memberLit = Literal(site.MemberName);
                var msgLit = Literal(site.DefaultMessage);
                var typeArgument = site.ExceptionType.Length == 0 ? "" : ", " + Literal(site.ExceptionType);
                writer.AppendLine(
                    $"new {ErrorSiteType}({site.SiteId}u, {fileLit}, {site.Line}, {site.Column}, {memberLit}, " +
                    $"{msgLit}{typeArgument}),");
            }

            writer.AppendLine("};");
        }

        writer.AppendLine();
    }
}