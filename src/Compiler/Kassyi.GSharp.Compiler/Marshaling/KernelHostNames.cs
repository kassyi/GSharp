using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// Names and signatures of the host members and per-parameter locals that the generator emits for one kernel, so that
/// overloaded kernels get distinct members and user parameter names never collide with generated locals (#406).
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><description><c>Launch{Name}</c> stays a C# overload: it takes the kernel's own parameter types.</description></item>
///   <item><description>An overloaded kernel's <c>Launch{Name}Ptr</c> takes <c>GpuBuffer&lt;T&gt;</c> for its device pointers and forwards to a private <c>IntPtr</c> implementation; a kernel that is not overloaded keeps the public <c>IntPtr</c> version.</description></item>
///   <item><description>The other members (<c>__gsharp_hfunc_*</c>, <c>*_Source</c>, <c>WarmupFunctionPointer*</c>, <c>__gsharp_delegate_*</c>) are keyed by <see cref="KernelEmission.MemberKey"/>.</description></item>
///   <item><description>Per-parameter launcher locals use <c>__gsharp_{kind}_{ordinal}</c> (<see cref="KernelParameterShape.Ordinal"/>).</description></item>
/// </list>
/// Whether a kernel is overloaded depends on its siblings, which <see cref="KernelClassModel.Create"/> decides.
/// </remarks>
internal static class KernelHostNames
{
    private const string LaunchPrefix = "Launch";
    private const string PointerSuffix = "Ptr";
    private const string WarmupPrefix = "WarmupFunctionPointer";

    /// <summary>The public launch option parameters appended to generated kernel wrappers.</summary>
    internal static readonly ImmutableArray<LaunchOption> LaunchOptions =
        ImmutableArray.Create(
            new LaunchOption("uint", "gridDimX", "1"),
            new LaunchOption("uint", "gridDimY", "1"),
            new LaunchOption("uint", "gridDimZ", "1"),
            new LaunchOption("uint", "blockDimX", "1"),
            new LaunchOption("uint", "blockDimY", "1"),
            new LaunchOption("uint", "blockDimZ", "1"),
            new LaunchOption("uint", "sharedMemBytes", "0"),
            new LaunchOption("global::System.IntPtr", "hStream", "default"),
            new LaunchOption("global::System.ReadOnlySpan<global::System.Collections.Generic.KeyValuePair<string, string>>", "macros", "default"));

    /// <summary>
    /// The launch option names joined by <c>, </c>: the arguments that forward the options to another wrapper, and the
    /// list in the GSH0106 message.
    /// </summary>
    public static readonly string LaunchOptionNames = BuildLaunchOptionNames();

    internal static readonly string LaunchOptionParameters = BuildLaunchOptionParameters();

    /// <summary>Whether <paramref name="name"/> is one of the public launch option parameters of the generated host wrapper (GSH0106).</summary>
    public static bool IsReservedLaunchParameterName(string name)
    {
        for (var i = 0; i < LaunchOptions.Length; i++)
        {
            if (LaunchOptions[i].Name == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildLaunchOptionNames()
    {
        using var names = new SourceWriter();
        for (var i = 0; i < LaunchOptions.Length; i++)
        {
            names.AppendIf(i > 0, ", ");
            names.Append(LaunchOptions[i].Name);
        }

        return names.ToString();
    }

    private static string BuildLaunchOptionParameters()
    {
        using var parameters = new SourceWriter();
        for (var i = 0; i < LaunchOptions.Length; i++)
        {
            if (i > 0)
            {
                // [WHY] The wrappers have always been written "uint blockDimY = 1,uint blockDimZ = 1"; existing output is
                // not respaced (transpiler-emission section 3), so the missing space is kept, keyed by name
                parameters.Append(LaunchOptions[i].Name == "blockDimZ" ? "," : ", ");
            }

            var opt = LaunchOptions[i];
            parameters.Append($"{opt.Type} {opt.Name} = {opt.DefaultValue}");
        }

        return parameters.ToString();
    }

    /// <summary>The kernel in a run-time error of the CPU paths: <c>Type.Method</c>.</summary>
    public static string GetMessageName(IMethodSymbol kernel) => kernel.ContainingType.Name + "." + kernel.Name;

    /// <summary>The name of the managed-array launch wrapper, <c>Launch{Name}</c>.</summary>
    public static string GetLaunchName(in KernelHostModel kernel) => LaunchPrefix + kernel.Name;

    /// <summary>The name of the public <c>GpuBuffer&lt;T&gt;</c> launch wrapper of an overloaded kernel, <c>Launch{Name}Ptr</c>.</summary>
    public static string GetTypedPointerLaunchName(in KernelHostModel kernel) => GetLaunchName(kernel) + PointerSuffix;

    /// <summary>The name of the <c>IntPtr</c> launch wrapper: public for a kernel that is not overloaded, private otherwise.</summary>
    public static string GetPointerLaunchName(in KernelEmission kernel) => GetPointerLaunchName(kernel.MemberKey);

    /// <summary>The name of the <c>IntPtr</c> launch wrapper of the kernel keyed <paramref name="memberKey"/>.</summary>
    public static string GetPointerLaunchName(string memberKey) => LaunchPrefix + memberKey + PointerSuffix;

    /// <summary>
    /// The nested root class that G# declares in the user's class for the classes that hold its generated static
    /// fields, <c>__gsharp_host</c>, the one name besides <c>AotContexts</c> that the user's class reserves for G#
    /// (<see cref="LauncherSignatures.ClassMemberNames"/>). The root has no static field itself: each leaf is a class of
    /// its own, so that it is initialized when its first field is read (ECMA-335 II.10.5.3.2, beforefieldinit),
    /// not with the root. The fields are not members of the user's class, because a static initializer of that class
    /// that calls a launcher would read them before the generated part of the class has initialized them. Every part
    /// of the class that declares a leaf (kernels, <c>[CudaImport]</c>, YAML) declares the root with
    /// <see cref="OpenRoot"/>, so the root and the leaves with several parts are <c>partial</c>.
    /// </summary>
    public const string GeneratedRootClassName = GSharpInternalNames.Launcher.GeneratedRoot;

    /// <summary>
    /// Writes the declaration of <see cref="GeneratedRootClassName"/> and opens its braces; the leaves go inside. The one
    /// place that writes the heading, so the modifiers are the same in every part of the class (CS0262).
    /// </summary>
    // internal static partial class __gsharp_host { <leaves> }
    public static SourceWriterScope OpenRoot(SourceWriter writer)
    {
        writer.AppendLine("internal static partial class " + GeneratedRootClassName);
        return writer.Scope();
    }

    /// <summary>
    /// The leaf of <see cref="GeneratedRootClassName"/> that the wrapper class declares when its kernels have error
    /// sites; it holds the error site table in <see cref="ErrorSitesFieldName"/>.
    /// </summary>
    public const string ErrorSitesClassName = GSharpInternalNames.Launcher.ErrorSiteHolder;

    /// <summary>The field of <see cref="ErrorSitesClassName"/> that holds the error site table.</summary>
    public const string ErrorSitesFieldName = "Table";

    /// <summary>
    /// The leaf of <see cref="GeneratedRootClassName"/> that the wrapper class declares for the CUDA function fields of
    /// its launchers (<see cref="GetFunctionPointerFieldName"/>). It is <c>partial</c>, so that a second generated part
    /// of the class cannot declare it twice.
    /// </summary>
    public const string FunctionsClassName = GSharpInternalNames.Launcher.FunctionHolder;

    /// <summary>
    /// The leaf of <see cref="GeneratedRootClassName"/> that a class with <c>[CudaImport]</c> or YAML module launchers
    /// declares for the fields that hold the bytes of its modules (<see cref="AotModuleNames.GetModuleFieldName"/>).
    /// Both kinds of launcher can declare it in the same class, so it is <c>partial</c>.
    /// </summary>
    public const string ModulesClassName = GSharpInternalNames.Launcher.ModuleHolder;

    /// <summary>
    /// The error site table as a launcher names it: <c>{class}.__gsharp_host.__gsharp_sites.Table</c>, with
    /// <paramref name="classQualifiedName"/> the <c>global::</c>-qualified class, so that nothing the launcher declares
    /// (a parameter named <c>__gsharp_host</c>) can shadow the root.
    /// </summary>
    public static string GetErrorSitesExpression(string classQualifiedName) =>
        GetLeafExpression(classQualifiedName, ErrorSitesClassName, ErrorSitesFieldName);

    /// <summary>
    /// The field <paramref name="fieldName"/> of <see cref="FunctionsClassName"/>, class-qualified as
    /// <see cref="GetErrorSitesExpression"/>: <c>{class}.__gsharp_host.__gsharp_functions.__gsharp_hfunc_{key}</c>.
    /// </summary>
    public static string GetFunctionExpression(string classQualifiedName, string fieldName) =>
        GetLeafExpression(classQualifiedName, FunctionsClassName, fieldName);

    /// <summary>
    /// The field <paramref name="fieldName"/> of <see cref="ModulesClassName"/>, class-qualified as
    /// <see cref="GetErrorSitesExpression"/>: <c>{class}.__gsharp_host.__gsharp_modules.__gsharp_module_{module}</c>.
    /// </summary>
    public static string GetModuleExpression(string classQualifiedName, string fieldName) =>
        GetLeafExpression(classQualifiedName, ModulesClassName, fieldName);

    // An empty class name leaves the root bare (a [CudaImport] class that no name reaches, CudaImportGenerator)
    private static string GetLeafExpression(string classQualifiedName, string leaf, string fieldName) =>
        classQualifiedName.Length == 0
            ? $"{GeneratedRootClassName}.{leaf}.{fieldName}"
            : $"{classQualifiedName}.{GeneratedRootClassName}.{leaf}.{fieldName}";

    /// <summary>
    /// The constant that holds the generated source of a kernel with <c>GSharpEmitSource</c>, <c>{key}_Source</c>.
    /// </summary>
    public static string GetSourceConstantName(string memberKey) => memberKey + "_Source";

    /// <summary>
    /// The suffix of the per-kernel host members (<see cref="KernelEmission.MemberKey"/>): the name, or
    /// <c>{name}__o{n}</c> for an overloaded kernel.
    /// </summary>
    public static string GetMemberKey(in KernelHostModel kernel, bool isOverloaded) =>
        isOverloaded
            ? $"{kernel.Name}__o{kernel.OverloadOrdinal.ToString(CultureInfo.InvariantCulture)}"
            : kernel.Name;

    /// <summary>The class-qualified <see cref="GetPointerLaunchName"/> call target, so a parameter of the same name cannot shadow it.</summary>
    public static string GetQualifiedPointerLaunchName(in KernelEmission kernel) =>
        $"{kernel.Host.ClassQualifiedName}.{GetPointerLaunchName(kernel)}";

    /// <summary>
    /// The static field that resolves the CUDA function of a kernel per context, <c>__gsharp_hfunc_{key}</c>, a field
    /// of <see cref="FunctionsClassName"/>.
    /// </summary>
    public static string GetFunctionPointerFieldName(string memberKey) =>
        GSharpInternalNames.Launcher.FunctionPointerFieldPrefix + memberKey;

    /// <summary>
    /// The static field of <see cref="FunctionsClassName"/> that holds the <c>RecursionNote</c> of a kernel that reaches
    /// recursion, <c>__gsharp_recursion_{key}</c>: made once, so that a launch notes the kernel without allocating.
    /// </summary>
    public static string GetRecursionNoteFieldName(string memberKey) =>
        GSharpInternalNames.Launcher.RecursionNoteFieldPrefix + memberKey;

    /// <summary>The static field tracking whether a kernel's layout guards have passed, <c>__gsharp_layout_checked_{key}</c>.</summary>
    public static string GetLayoutCheckedFieldName(string memberKey) =>
        GSharpInternalNames.Launcher.LayoutCheckedFieldPrefix + memberKey;

    /// <summary>The method that preloads the CUDA module and resolves the function pointer, <c>WarmupFunctionPointer{key}</c>.</summary>
    public static string GetWarmupMethodName(string memberKey) => WarmupPrefix + memberKey;

    /// <summary>The private CPU P/Invoke delegate type of a kernel, <c>__gsharp_delegate_{key}</c>.</summary>
    public static string GetDelegateTypeName(in KernelEmission kernel) =>
        GSharpInternalNames.Launcher.DelegateTypePrefix + kernel.MemberKey;

    /// <summary>Returns the generated launcher local variable name for <paramref name="parameter"/> of kind <paramref name="kind"/>.</summary>
    public static string GetLocal(LauncherLocal kind, in KernelParameterShape parameter) =>
        FormatOrdinal(GetPrefix(kind), parameter.Ordinal);

    /// <summary>
    /// Returns the generated launcher local variable name of kind <paramref name="kind"/> for the parameter at
    /// <paramref name="ordinal"/>.
    /// </summary>
    public static string GetLocal(LauncherLocal kind, int ordinal) => FormatOrdinal(GetPrefix(kind), ordinal);

    private static string GetPrefix(LauncherLocal kind) => kind switch
    {
        LauncherLocal.DevicePointer => GSharpInternalNames.Launcher.DevicePointerPrefix,
        LauncherLocal.Proxy => GSharpInternalNames.Launcher.ProxyPrefix,
        LauncherLocal.NullableProxy => GSharpInternalNames.Launcher.NullableProxyPrefix,
        LauncherLocal.Native => GSharpInternalNames.Launcher.NativePrefix,
        LauncherLocal.Pinned => GSharpInternalNames.Launcher.PinnedPrefix,
        LauncherLocal.PinnedTemp => GSharpInternalNames.Launcher.PinnedTempPrefix,
        LauncherLocal.ScalarPointer => GSharpInternalNames.Launcher.ScalarPointerPrefix,
        LauncherLocal.InValue => GSharpInternalNames.Launcher.InValuePrefix,
        LauncherLocal.Size => GSharpInternalNames.Launcher.SizePrefix,
        LauncherLocal.Shadow => GSharpInternalNames.Launcher.ShadowPrefix,
        LauncherLocal.SharedShadow => GSharpInternalNames.Launcher.SharedShadowPrefix,
        LauncherLocal.AllocatedPointers => GSharpInternalNames.Launcher.AllocatedPointersPrefix,
        LauncherLocal.ElementIndex => GSharpInternalNames.Launcher.ElementIndexPrefix,
        LauncherLocal.HostSpan => GSharpInternalNames.Launcher.HostSpanPrefix,
        LauncherLocal.Element => GSharpInternalNames.Launcher.ElementPrefix,
        LauncherLocal.CopySource => GSharpInternalNames.Launcher.CopySourcePrefix,
        LauncherLocal.CopyBuffer => GSharpInternalNames.Launcher.CopyBufferPrefix,
        LauncherLocal.CopyIndex => GSharpInternalNames.Launcher.CopyIndexPrefix,
        LauncherLocal.CSharpArgument => GSharpInternalNames.Launcher.CSharpArgumentPrefix,
        LauncherLocal.CSharpPinned => GSharpInternalNames.Launcher.CSharpPinnedPrefix,
        LauncherLocal.CSharpLength => GSharpInternalNames.Launcher.CSharpLengthPrefix,
        LauncherLocal.KernelArgument => GSharpInternalNames.Launcher.KernelArgumentPrefix,
        LauncherLocal.OutValue => GSharpInternalNames.Launcher.OutValuePrefix,
        LauncherLocal.AliasPinned => GSharpInternalNames.Launcher.AliasPinPrefix,
        LauncherLocal.AliasCopy => GSharpInternalNames.Launcher.AliasCopyPrefix,
        LauncherLocal.AliasStart => GSharpInternalNames.Launcher.AliasStartPrefix,
        LauncherLocal.AliasReference => GSharpInternalNames.Launcher.AliasReferencePrefix,
        LauncherLocal.ReferenceSlot => GSharpInternalNames.Launcher.ReferenceSlotPrefix,
        LauncherLocal.SharedReferenceSlot => GSharpInternalNames.Launcher.ReferenceSlotSharedPrefix,
        LauncherLocal.ReferenceReadBack => GSharpInternalNames.Launcher.ReferenceReadBackPrefix,
        LauncherLocal.ReferenceValue => GSharpInternalNames.Launcher.ReferenceValuePrefix,
        _ => throw new System.ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    /// <summary>Formats a kernel as <c>Name(type, type)</c> for diagnostics.</summary>
    public static string FormatSignature(string name, EquatableArray<KernelParameterShape> parameters)
    {
        using var writer = new SourceWriter();
        writer.Append(name).Append('(');
        for (var i = 0; i < parameters.Length; i++)
        {
            if (i > 0)
            {
                writer.Append(", ");
            }

            AppendRefKind(writer, parameters[i].RefKind);
            writer.Append(parameters[i].TypeName);
        }

        writer.Append(')');
        return writer.ToString();
    }

    private static string FormatOrdinal(string prefix, int ordinal) =>
        prefix + ordinal.ToString(CultureInfo.InvariantCulture);

    private static void AppendRefKind(SourceWriter writer, RefKind refKind)
    {
        switch (refKind)
        {
            case RefKind.Ref:
                writer.Append("ref ");
                break;
            case RefKind.Out:
                writer.Append("out ");
                break;
            case RefKind.In:
                writer.Append("in ");
                break;
        }
    }
}
