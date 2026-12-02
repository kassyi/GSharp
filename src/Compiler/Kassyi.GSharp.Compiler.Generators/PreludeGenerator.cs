using System.Globalization;
using Kassyi.GSharp.Cuda;
using Kassyi.GSharp.Hashing;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Resolves and embeds <c>Prelude.cu</c> and <c>Prelude.cpp</c> (including relative <c>#include</c> directives) into
/// compile-time C# string constants, eliminating runtime <c>System.Reflection</c> resource lookups in the compiler.
/// </summary>
public static class PreludeGenerator
{
    private const string IncludePrefix = "#include \"";

    private static readonly StringComparer s_pathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Reads prelude resource files from <paramref name="resourcesDir"/> and writes <c>GSharpPreludeResources.g.cs</c>
    /// to <paramref name="outputDir"/>, with the hash of the preludes and of <c>InternalNames.yml</c> in the same
    /// directory.
    /// </summary>
    public static void Run(string resourcesDir, string outputDir)
    {
        Directory.CreateDirectory(outputDir);

        var cudaPrelude = LoadAndResolvePrelude(resourcesDir, "Prelude.cu", isCuda: true);
        var cppPrelude = LoadAndResolvePrelude(resourcesDir, "Prelude.cpp", isCuda: false);
        var cppStackThreads = LoadAndResolvePrelude(resourcesDir, Path.Combine("Prelude", "StackThreads.hpp"),
            isCuda: false);

        // The headers that a module gets only when its device code names their type (NativeModuleAssembler); a resource
        // folder without one has none of that type, so the header is optional
        var stringViewPath = Path.Combine("Prelude", "StringView.hpp");
        var stringView = File.Exists(Path.Combine(resourcesDir, stringViewPath))
            ? LoadAndResolvePrelude(resourcesDir, stringViewPath, isCuda: false)
            : "";
        var valueTuplePath = Path.Combine("Prelude", "ValueTuple.hpp");
        var valueTuple = File.Exists(Path.Combine(resourcesDir, valueTuplePath))
            ? LoadAndResolvePrelude(resourcesDir, valueTuplePath, isCuda: false)
            : "";

        var internalNames = File.ReadAllText(Path.Combine(resourcesDir, "InternalNames.yml"), Encoding.UTF8);
        var source = GenerateSource(cudaPrelude, cppPrelude, cppStackThreads, stringView, valueTuple, internalNames);
        File.WriteAllText(Path.Combine(outputDir, "GSharpPreludeResources.g.cs"), source, Encoding.UTF8);
    }

    private static string LoadAndResolvePrelude(string resourcesDir, string rootFileName, bool isCuda)
    {
        var rootPath = Path.GetFullPath(Path.Combine(resourcesDir, rootFileName));
        if (!File.Exists(rootPath))
        {
            throw new GeneratorInputException(rootPath, 0, "The prelude file does not exist.");
        }

        var content = ReadText(rootPath) + "\n";
        var includeChain = new List<string> { rootPath };
        var resolved = RemoveIndentation(ResolveEmbeddedIncludes(
            resourcesDir, rootPath, content, isCuda, atDocumentEnd: true, includeChain));
        return isCuda ? PrependNvccMinimumGuard(resolved) : resolved;
    }

    private static string PrependNvccMinimumGuard(string cudaPrelude)
    {
        using var writer = new SourceWriter();
        writer.Append("#if !defined(__CUDACC_VER_MAJOR__)\n");
        writer.Append("#error \"The G# CUDA prelude must be compiled by nvcc ");
        writer.Append("(__CUDACC_VER_MAJOR__ is not defined).\"\n");
        writer.Append($"#elif __CUDACC_VER_MAJOR__ < {NvccMinimum.MajorRelease}\n");
        writer.Append($"#error \"G# needs the CUDA Toolkit {NvccMinimum.MajorRelease}.0 or later ");
        writer.Append($"(nvcc __CUDACC_VER_MAJOR__ is below {NvccMinimum.MajorRelease}). Install a newer nvcc.\"\n");
        writer.Append("#endif\n");
        writer.Append(cudaPrelude);
        return writer.ToString();
    }

    // Generated code is left-aligned (transpiler-emission §3); the resources stay indented for reading. They contain
    // no raw string literal, so the leading whitespace of a line is never part of a value.
    private static string RemoveIndentation(string text)
    {
        using var unindented = new SourceWriter();
        var atLineStart = true;
        foreach (var c in text)
        {
            if (atLineStart && c is ' ' or '\t')
            {
                continue;
            }

            unindented.Append(c);
            atLineStart = c == '\n';
        }

        return unindented.ToString();
    }

    // Replaces each #include "<path>" of content (the text of file) with the resolved text of <resourcesDir>/<path>.
    // atDocumentEnd: nothing but whitespace follows this text in the whole prelude. For the C++ prelude, a header
    // included there loses one trailing line break. includeChain: the files being resolved, outermost first.
    private static string ResolveEmbeddedIncludes(
        string resourcesDir,
        string file,
        string content,
        bool isCuda,
        bool atDocumentEnd,
        List<string> includeChain)
    {
        using var resolved = new SourceWriter();
        var copied = 0;

        while (FindInclude(file, content, copied) is { } include)
        {
            var includedFilePath = ResolveIncludedFilePath(resourcesDir, file, content, include, includeChain);
            var includedAtDocumentEnd = atDocumentEnd && content.AsSpan(include.PathEnd + 1).Trim().IsEmpty;
            var includedContent = LoadIncludedContent(includedFilePath, isCuda, includedAtDocumentEnd);

            includeChain.Add(includedFilePath);
            var resolvedInclude = ResolveEmbeddedIncludes(
                resourcesDir,
                includedFilePath,
                includedContent,
                isCuda,
                includedAtDocumentEnd,
                includeChain
            );
            includeChain.RemoveAt(includeChain.Count - 1);

            resolved.Append(content, copied, include.Index - copied);
            resolved.Append(resolvedInclude);
            copied = include.PathEnd + 1;
        }

        resolved.Append(content, copied, content.Length - copied);
        return resolved.ToString();
    }

    // The first #include "<path>" of content at or after copied, or null when there is none.
    private static IncludeDirective? FindInclude(string file, string content, int copied)
    {
        var index = content.IndexOf(IncludePrefix, copied, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var line = LineOf(content, index);
        var pathStart = index + IncludePrefix.Length;
        var pathEnd = content.IndexOfAny(['"', '\n'], pathStart);
        if (pathEnd < 0 || content[pathEnd] != '"')
        {
            throw new GeneratorInputException(
                file, line, "The #include directive has no closing quote on its line.");
        }

        return new IncludeDirective(index, pathStart, pathEnd, line);
    }

    private static string ResolveIncludedFilePath(
        string resourcesDir,
        string file,
        string content,
        IncludeDirective include,
        List<string> includeChain)
    {
        var (pathStart, pathEnd, line) = (include.PathStart, include.PathEnd, include.Line);
        var relativeInclude = string.Create(pathEnd - pathStart, (content, pathStart), static (span, state) =>
        {
            var src = state.content.AsSpan(state.pathStart, span.Length);
            for (var i = 0; i < span.Length; i++)
            {
                var c = src[i];
                span[i] = c is '/' or '\\' ? Path.DirectorySeparatorChar : c;
            }
        });
        var includedFilePath = Path.GetFullPath(Path.Combine(resourcesDir, relativeInclude));
        if (!File.Exists(includedFilePath))
        {
            throw new GeneratorInputException(file, line,
                $"Cannot find the included file '{content[pathStart..pathEnd]}' ({includedFilePath}); " +
                "prelude includes are relative to the resources directory.");
        }

        if (includeChain.FindIndex(p => s_pathComparer.Equals(p, includedFilePath)) >= 0)
        {
            throw new GeneratorInputException(
                file, line, $"Include cycle: {DescribeCycle(includeChain, includedFilePath)}.");
        }

        return includedFilePath;
    }

    private static string LoadIncludedContent(string includedFilePath, bool isCuda, bool includedAtDocumentEnd)
    {
        var includedContent = ReadText(includedFilePath);
        if (!isCuda && includedAtDocumentEnd)
        {
            includedContent = TrimOneTrailingNewline(includedContent);
        }

        return includedContent;
    }

    // "Prelude.cu -> a.cuh -> b.cuh -> a.cuh" (file names only).
    private static string DescribeCycle(List<string> includeChain, string repeated)
    {
        using var cycle = new SourceWriter();
        foreach (var path in includeChain)
        {
            cycle.Append($"{Path.GetFileName(path)} -> ");
        }

        cycle.Append(Path.GetFileName(repeated));
        return cycle.ToString();
    }

    private static int LineOf(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index; i++)
        {
            line += text[i] == '\n' ? 1 : 0;
        }

        return line;
    }

    private static string ReadText(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string TrimOneTrailingNewline(string text)
    {
        if (text.EndsWith("\r\n", StringComparison.Ordinal))
        {
            return text[..^2];
        }

        if (text.EndsWith("\n", StringComparison.Ordinal))
        {
            return text[..^1];
        }

        return text;
    }

    private static string GenerateSource(
        string cudaPrelude,
        string cppPrelude,
        string cppStackThreads,
        string stringView,
        string valueTuple,
        string internalNames)
    {
        using var writer = new SourceWriter();
        writer.AppendGeneratedFileHeader();
        writer.Line();
        writer.Line("namespace Kassyi.GSharp.Compiler;");
        writer.Line();
        writer.AppendExcludeFromCodeCoverageAttribute();
        writer.Line("internal static class GSharpPreludeResources");
        using (writer.Scope())
        {
            writer.AppendLine($"public const string Cuda = {CSharpStringLiteral.Quote(cudaPrelude)};");
            writer.Line();
            writer.AppendLine($"public const string Cpp = {CSharpStringLiteral.Quote(cppPrelude)};");
            writer.Line();
            writer.AppendLine($"public const string CppStackThreads = {CSharpStringLiteral.Quote(cppStackThreads)};");
            writer.Line();
            writer.Line("/// <summary>The string view header, which a module gets when its device code names <c>__gsharp_string</c>.</summary>");
            writer.AppendLine($"public const string StringView = {CSharpStringLiteral.Quote(stringView)};");
            writer.Line();
            writer.Line("/// <summary>The ValueTuple header, which a module gets when its device code names <c>System_ValueTuple</c>.</summary>");
            writer.AppendLine($"public const string ValueTuple = {CSharpStringLiteral.Quote(valueTuple)};");
            writer.Line();
            writer.Line("/// <summary>");
            writer.Line(
                "/// The FNV-1a 64 hash of <see cref=\"Cuda\"/>, <see cref=\"Cpp\"/>, " +
                "<see cref=\"CppStackThreads\"/>, <see cref=\"StringView\"/>, <see cref=\"ValueTuple\"/> and <c>InternalNames.yml</c> (the");
            writer.Line("/// spelling of the generated names), without carriage returns.");
            writer.Line("/// </summary>");
            var hash = ComputeHash(cudaPrelude, cppPrelude, cppStackThreads, stringView + valueTuple, internalNames);
            writer.AppendLine($"public const string Hash = \"{hash}\";");
        }

        return writer.ToString();
    }

    // [WHY] A device code export records this hash with its record layout (GpuDeviceExportAttribute.PreludeHash),
    // and a consumer compares it with its own: an imported text calls the prelude's helpers and spells the generated
    // names as InternalNames.yml does. The stack threads header is part of the C++ prelude of a
    // GSharpNativeBarrierModel=Stack build, so it counts as well. Carriage returns are skipped, so a Windows checkout
    // (CRLF) and a WSL one (LF) give the same hash.
    private static string ComputeHash(string cudaPrelude, string cppPrelude, string cppStackThreads, string onDemand,
        string internalNames)
    {
        var hash = new Fnv1A64();
        foreach (var c in cudaPrelude + cppPrelude + cppStackThreads + onDemand + internalNames)
        {
            if (c != '\r')
            {
                hash.Append(c);
            }
        }

        return hash.Value.ToString("x16", CultureInfo.InvariantCulture);
    }

    // An #include "<path>" directive: Index is the position of '#', PathStart and PathEnd enclose the path (PathEnd is
    // the closing quote), Line is the 1-based line of the directive.
    private readonly record struct IncludeDirective(int Index, int PathStart, int PathEnd, int Line);
}
