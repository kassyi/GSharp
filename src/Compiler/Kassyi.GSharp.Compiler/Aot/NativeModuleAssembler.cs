using Kassyi.GSharp.Compiler.Models;

namespace Kassyi.GSharp.Compiler.Aot;

/// <summary>
/// Assembles the text of the native module (the AOT <c>.g.cu</c> / <c>.g.cpp</c> body and the shared device code) from
/// the transpiled methods. Pure: it reports nothing and touches no files; <see cref="AotArtifactWriter"/> writes the
/// result.
/// </summary>
internal static class NativeModuleAssembler
{
    /// <summary>The device functions without repeats, in their first order (one result per function and dialect).</summary>
    public static ImmutableArray<TranspiledDeviceMethodResult>.Builder GetDistinctDeviceMethods(
        ImmutableArray<TranspiledDeviceMethodResult> deviceMethods)
    {
        var distinct = ImmutableArray.CreateBuilder<TranspiledDeviceMethodResult>();
        deviceMethods
            .AsStackEnumerable()
            .AddIf(distinct, new HashSet<TranspiledDeviceMethodResult>(), static (m, seen) => seen.Add(m));
        return distinct;
    }

    // System.ValueTuple as the device code spells it: the legacy name that CppNameFormatter writes for a type of the
    // base class library, as for System_Nullable, not a __gsharp_ name of InternalNames.yml
    private const string ValueTupleTypeName = "System_ValueTuple";

    /// <summary>
    /// The headers that a module gets only when its device code names a type they define or a function of it, as the
    /// names that mark the need (the first is the type) and the header text. A new header (a type of the base class library that the device needs) is one more row.
    /// </summary>
    public static readonly ImmutableArray<(ImmutableArray<string> Marks, string Source)> OnDemandHeaders =
    [
        (
            [
                GSharpInternalNames.Prelude.StringView,
                GSharpInternalNames.Prelude.StringOf,
                GSharpInternalNames.Prelude.StringLength,
                GSharpInternalNames.Prelude.StringAt,
                GSharpInternalNames.Prelude.StringEquals,
                GSharpInternalNames.Prelude.StringIsNullOrEmpty
            ],
            GSharpPreludeResources.StringView
        ),
        ([ValueTupleTypeName], GSharpPreludeResources.ValueTuple),
    ];

    /// <summary>The prelude that precedes the device code in the dialect's native module.</summary>
    public static string GetPreludeSource(ITranspilerDialect dialect) =>
        dialect.IsCuda ? GSharpPreludeResources.Cuda : GSharpPreludeResources.Cpp;

    /// <summary>
    /// <see cref="GetPreludeSource(ITranspilerDialect)"/> followed by the <see cref="OnDemandHeaders"/> that
    /// <paramref name="deviceSource"/> (the device code of the module, imported code included) names.
    /// </summary>
    public static string GetPreludeSource(ITranspilerDialect dialect, string deviceSource) =>
        AppendOnDemandHeaders(GetPreludeSource(dialect), deviceSource);

    /// <summary>
    /// The <see cref="OnDemandHeaders"/> marks that the sources of <paramref name="kernels"/> (the kernels of a module) spell,
    /// separated by spaces: the device code that the prelude is chosen from has them in the same form, so a kernel that
    /// names a type without a device function doing so still gets its header.
    /// </summary>
    public static string FindOnDemandMarks(ImmutableArray<TranspiledKernelResult> kernels, bool isCuda)
    {
        var marks = "";
        foreach (var (rowMarks, _) in OnDemandHeaders)
        {
            foreach (var kernel in kernels)
            {
                if (SpellsAny(kernel.GetSource(isCuda), rowMarks))
                {
                    marks += rowMarks[0] + " ";
                    break;
                }
            }
        }

        return marks;
    }

    /// <summary>
    /// <see cref="GetPreludeSource(in GeneratorConfig)"/> followed by the <see cref="OnDemandHeaders"/> that
    /// <paramref name="deviceSource"/> names.
    /// </summary>
    public static string GetPreludeSource(in GeneratorConfig config, string deviceSource) =>
        AppendOnDemandHeaders(GetPreludeSource(in config), deviceSource);

    /// <summary>
    /// Appends to <paramref name="preludeSource"/> the header of each <see cref="OnDemandHeaders"/> row whose mark
    /// <paramref name="deviceSource"/> spells as a whole identifier (<c>__gsharp_string</c> is not found in
    /// <c>__gsharp_string_char</c>); a module that names none gets the prelude unchanged.
    /// </summary>
    public static string AppendOnDemandHeaders(string preludeSource, string deviceSource)
    {
        foreach (var (marks, source) in OnDemandHeaders)
        {
            if (SpellsAny(deviceSource, marks))
            {
                preludeSource += "\n" + source;
            }
        }

        return preludeSource;
    }

    private static bool SpellsAny(string text, ImmutableArray<string> identifiers)
    {
        foreach (var identifier in identifiers)
        {
            if (ContainsIdentifier(text, identifier))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsIdentifier(string text, string identifier)
    {
        var index = text.IndexOf(identifier, StringComparison.Ordinal);
        while (index >= 0)
        {
            var end = index + identifier.Length;
            if ((index == 0 || !IsIdentifierChar(text[index - 1])) && (end == text.Length || !IsIdentifierChar(text[end])))
            {
                return true;
            }

            index = text.IndexOf(identifier, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static bool IsIdentifierChar(char c) => c is '_' or (>= '0' and <= '9') or (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    /// <summary>
    /// The prelude that precedes the device code in the dialect's native module, with the native stack runtime header
    /// appended when the module runs its GPU threads on their own stacks
    /// (<see cref="GeneratorConfig.RunsOnNativeStacks"/>).
    /// </summary>
    public static string GetPreludeSource(in GeneratorConfig config)
    {
        if (!config.RunsOnNativeStacks)
        {
            return GetPreludeSource(config.CreateDialect());
        }

        var preludeSource = GSharpPreludeResources.Cpp + GSharpPreludeResources.CppStackThreads;
        if (config.NativeStackBytes is { } stackBytes)
        {
            preludeSource =
                $"#define __GSHARP_STACK_RESERVE_BYTES ({stackBytes.ToString(CultureInfo.InvariantCulture)}u)\n" +
                preludeSource;
        }

        return preludeSource;
    }

    /// <summary>
    /// The device functions as forward declarations followed by their bodies. On the CPU dialects a frame embeds the
    /// frames of its calls by value, so a callee's body comes before its caller's.
    /// </summary>
    public static string AssembleDeviceSource(IReadOnlyList<TranspiledDeviceMethodResult> deviceMethods, bool isCuda)
    {
        using var deviceSource = new SourceWriter();

        // Pass 1: Forward declarations
        foreach (var method in deviceMethods)
        {
            deviceSource.AppendLine(method.GetSignature(isCuda));
        }

        // Pass 2: Method bodies. A frame embeds the frames of its calls by value, so callees come first (CPU dialects).
        var methodsByFrame = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < deviceMethods.Count; i++)
        {
            if (deviceMethods[i].FrameName.Length > 0)
            {
                methodsByFrame[deviceMethods[i].FrameName] = i;
            }
        }

        var emitted = new bool[deviceMethods.Count];
        for (var i = 0; i < deviceMethods.Count; i++)
        {
            appendBody(i);
        }

        return deviceSource.ToString();

        void appendBody(int index)
        {
            if (emitted[index])
            {
                return;
            }

            emitted[index] = true;
            var method = deviceMethods[index];
            if (!isCuda)
            {
                foreach (var dependency in method.FrameDependencies)
                {
                    if (methodsByFrame.TryGetValue(dependency, out var dependencyIndex))
                    {
                        appendBody(dependencyIndex);
                    }
                }
            }

            deviceSource.AppendLine(method.GetBody(isCuda));
        }
    }

    /// <summary>
    /// The <c>#include</c> targets that the kernels and device functions require in the module of one dialect: only what
    /// that dialect's transpilation asked for, not the other dialect's.
    /// </summary>
    public static HashSet<string> CollectIncludes(IReadOnlyList<TranspiledKernelResult> kernelMethods,
        IReadOnlyList<TranspiledDeviceMethodResult> deviceMethods, bool isCuda)
    {
        var requiredIncludes = new HashSet<string>();
        kernelMethods
            .AsStackEnumerable()
            .Do(
                (Includes: requiredIncludes, IsCuda: isCuda),
                static (method, s) => method.GetIncludes(s.IsCuda)
                    .AsStackEnumerable()
                    .AddTo(s.Includes)
            );
        deviceMethods
            .AsStackEnumerable()
            .Do(
                (Includes: requiredIncludes, IsCuda: isCuda),
                static (method, s) => method.GetIncludes(s.IsCuda)
                    .AsStackEnumerable()
                    .AddTo(s.Includes)
            );
        return requiredIncludes;
    }

    /// <summary>
    /// The source that stands for a method that a dialect could not transpile: one <c>#error</c> per reason
    /// (<see cref="TranspileFailure.Format"/>). A line break in a reason (from a message argument) becomes a space, so that
    /// each reason stays on its own directive line.
    /// </summary>
    public static string FormatTranspileFailures(IReadOnlyList<string> reasons)
    {
        using var writer = new SourceWriter();
        foreach (var reason in reasons)
        {
            writer.Append("#error \"");
            foreach (var c in reason)
            {
                if (c is '\r' or '\n')
                {
                    writer.Append(' ');
                    continue;
                }

                writer.AppendIf(c is '\\' or '"', "\\");
                writer.Append(c);
            }

            writer.AppendLine("\"");
        }

        return writer.ToString();
    }

    /// <summary>The native module body in its fixed order: includes, prelude, device code, kernels.</summary>
    public static string AssembleBody(HashSet<string> requiredIncludes, string preludeSource, string deviceSource,
        string kernelsSource)
    {
        using var body = new SourceWriter();
        AppendModulePreamble(in body, requiredIncludes, preludeSource, deviceSource);
        body.Append(kernelsSource);
        return body.ToString();
    }

    /// <summary>The native module body assembled directly from per-kernel sources in module order.</summary>
    public static string AssembleBody(HashSet<string> requiredIncludes, string preludeSource, string deviceSource,
        IReadOnlyList<string> kernelSources)
    {
        using var body = new SourceWriter();
        AppendModulePreamble(in body, requiredIncludes, preludeSource, deviceSource);
        foreach (var kernelSource in kernelSources)
        {
            body.AppendLine(kernelSource);
        }

        return body.ToString();
    }

    /// <summary>The shared header of a split CPU module: includes, prelude, and shared device code.</summary>
    public static string AssembleHeader(HashSet<string> requiredIncludes, string preludeSource, string deviceSource)
    {
        using var header = new SourceWriter();
        AppendModulePreamble(in header, requiredIncludes, preludeSource, deviceSource);
        return header.ToString();
    }

    /// <summary>
    /// One translation unit of a split CPU module: the shared header include followed by its kernels.
    /// </summary>
    public static string AssembleUnit(string headerFileName, IReadOnlyList<string> kernelSources,
        ImmutableArray<int> kernelIndices)
    {
        using var unit = new SourceWriter();
        unit.AppendLine($"#include \"{headerFileName}\"");
        foreach (var index in kernelIndices)
        {
            unit.AppendLine(kernelSources[index]);
        }

        return unit.ToString();
    }

    private static void AppendModulePreamble(in SourceWriter writer, HashSet<string> requiredIncludes,
        string preludeSource, string deviceSource)
    {
        foreach (var inc in requiredIncludes)
        {
            writer.AppendLine($"#include {inc}");
        }

        writer.Append(preludeSource).Append(deviceSource);
    }
}
