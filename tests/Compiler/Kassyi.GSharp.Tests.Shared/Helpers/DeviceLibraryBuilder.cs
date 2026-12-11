#nullable enable
using System.IO;

namespace Kassyi.GSharp.Tests.Shared.Helpers;

/// <summary>
/// Builds a G# library in memory, as its own build does (the generator runs on it and writes its device code export
/// records), and returns it as a metadata reference for a consumer compilation (cross-assembly-device-code.md §3.11).
/// </summary>
public static class DeviceLibraryBuilder
{
    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview);

    /// <summary>The library compiled from <paramref name="sources"/>, with the generator's output, as a reference.</summary>
    /// <param name="assemblyName">The assembly name of the library.</param>
    /// <param name="options">Build properties for the generator (<c>build_property.GSharpExportDeviceCode</c>, ...).</param>
    /// <param name="sources">The sources of the library.</param>
    public static MetadataReference Build(string assemblyName, Dictionary<string, string>? options, params string[] sources) =>
        BuildFiles(assemblyName, options, sources.Select((source, i) => ($"{assemblyName}_{i}.cs", source)).ToArray());

    /// <summary>The library compiled from <paramref name="sources"/> against other libraries.</summary>
    public static MetadataReference BuildWithReferences(string assemblyName, Dictionary<string, string>? options,
        MetadataReference[] references, params string[] sources) =>
        BuildFiles(assemblyName, options, references,
            sources.Select((source, i) => ($"{assemblyName}_{i}.cs", source)).ToArray());

    /// <summary>
    /// The library compiled from <paramref name="files"/> in that order, each at its path (the declaration order of a
    /// partial type follows the paths, its metadata the order of the files).
    /// </summary>
    public static MetadataReference BuildFiles(string assemblyName, Dictionary<string, string>? options,
        params (string Path, string Source)[] files) =>
        BuildFiles(assemblyName, options, [], files);

    /// <summary>
    /// The library of <see cref="Build"/> whose record of <paramref name="recordId"/> (a documentation comment ID) is
    /// marked failed for one dialect, as a build that could not transpile it for that dialect writes it; the text of
    /// both dialects stays.
    /// </summary>
    /// <param name="assemblyName">The assembly name of the library.</param>
    /// <param name="recordId">The ID of the record to mark.</param>
    /// <param name="failedProperty">The flag to set: <c>CudaFailed</c> or <c>CppFailed</c>.</param>
    /// <param name="sources">The sources of the library.</param>
    public static MetadataReference BuildWithFailedRecord(string assemblyName, string recordId, string failedProperty,
        params string[] sources)
    {
        var marked = 0;
        var library = BuildFiles(assemblyName, null, [],
            sources.Select((source, i) => ($"{assemblyName}_{i}.cs", source)).ToArray(),
            output => MarkRecordFailed(output, recordId, failedProperty, ref marked));
        return marked == 1
            ? library
            : throw new InvalidOperationException($"The library has {marked} records of '{recordId}', not one.");
    }

    /// <summary>
    /// A consumer compilation of <paramref name="source"/> that references the shared framework, Kassyi.GSharp.Core and
    /// <paramref name="libraries"/> only: no other G# library (Kassyi.GSharp.Stdlib.GpuMath, the test assemblies)
    /// whose declarations would change what the compiler looks for.
    /// </summary>
    public static CSharpCompilation CreateMinimalConsumer(string source, params MetadataReference[] libraries)
    {
        var compilation = CreateConsumer(source);
        var frameworkDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var corePath = typeof(Kassyi.GSharp.Core.Gpu).Assembly.Location;
        return compilation
            .WithReferences(compilation.References
                .Where(reference => reference is PortableExecutableReference { FilePath: { } path } &&
                                    (string.Equals(Path.GetDirectoryName(path), frameworkDirectory,
                                         StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(path, corePath, StringComparison.OrdinalIgnoreCase)))
                .Concat(libraries));
    }

    /// <summary>
    /// The library as <see cref="Build"/> makes it, with the <c>MayThrow</c> trait left out of its records: a library
    /// that an older G# built.
    /// </summary>
    public static MetadataReference BuildWithoutMayThrowTrait(string assemblyName, Dictionary<string, string>? options,
        params string[] sources) =>
        BuildFiles(assemblyName, options, [], sources.Select((source, i) => ($"{assemblyName}_{i}.cs", source)).ToArray(),
            WithoutMayThrowTrait);

    private static MetadataReference BuildFiles(string assemblyName, Dictionary<string, string>? options,
        MetadataReference[] references, (string Path, string Source)[] files) =>
        BuildFiles(assemblyName, options, references, files, static output => output);

    private static MetadataReference BuildFiles(string assemblyName, Dictionary<string, string>? options,
        MetadataReference[] references, (string Path, string Source)[] files,
        Func<Compilation, Compilation> editOutput)
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(files)
            .WithAssemblyName(assemblyName)
            .AddReferences(references);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new GpuKernelGenerator().AsSourceGenerator()],
            additionalTexts: null,
            parseOptions: s_parseOptions,
            optionsProvider: new TestAnalyzerConfigOptionsProvider("Cuda", options));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _);
        var output = editOutput(generated);

        using var image = new MemoryStream();
        var result = output.Emit(image);
        if (!result.Success)
        {
            throw new InvalidOperationException("The test library does not compile: " +
                string.Join(Environment.NewLine, result.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));
        }

        return MetadataReference.CreateFromImage(image.ToArray());
    }

    // [assembly: GpuDeviceExport(<version>, <hash>, <kind>, "<recordId>", ..., <failedProperty> = true)] in place of each
    // record of <recordId> in the generated sources; <marked> counts them
    private static Compilation MarkRecordFailed(Compilation output, string recordId, string failedProperty,
        ref int marked)
    {
        foreach (var tree in output.SyntaxTrees.ToArray())
        {
            var root = tree.GetRoot();
            var records = root.DescendantNodes()
                .OfType<AttributeSyntax>()
                .Where(attribute => attribute.ArgumentList is { Arguments: { Count: > 3 } arguments } &&
                                    arguments[3].Expression is LiteralExpressionSyntax { Token.ValueText: var id } &&
                                    string.Equals(id, recordId, StringComparison.Ordinal))
                .ToArray();
            if (records.Length == 0)
            {
                continue;
            }

            marked += records.Length;
            var flag = SyntaxFactory.AttributeArgument(
                SyntaxFactory.NameEquals(failedProperty),
                nameColon: null,
                SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression)
            );
            var edited = root.ReplaceNodes(records, (_, rewritten) => rewritten.AddArgumentListArguments(flag));
            output = output.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(edited, tree.Options));
        }

        return output;
    }

    // Removes the named argument MayThrow from the attributes that the generator wrote, as the syntax tree holds it
    private static Compilation WithoutMayThrowTrait(Compilation compilation)
    {
        foreach (var tree in compilation.SyntaxTrees.ToArray())
        {
            var root = tree.GetRoot();
            var traits = root.DescendantNodes()
                .OfType<AttributeArgumentSyntax>()
                .Where(static argument => argument.NameEquals?.Name.Identifier.ValueText == Kassyi.GSharp.Compiler.Models.DeviceExportAttributeNames.Traits.MayThrow)
                .ToArray();
            if (traits.Length > 0)
            {
                compilation = compilation.ReplaceSyntaxTree(tree,
                    tree.WithRootAndOptions(
                        root.RemoveNodes(traits, SyntaxRemoveOptions.KeepNoTrivia) ??
                        throw new InvalidOperationException("The trait removal left no tree."),
                        tree.Options));
            }
        }

        return compilation;
    }

    /// <summary>A consumer compilation of <paramref name="source"/> that references <paramref name="libraries"/>.</summary>
    public static CSharpCompilation CreateConsumer(string source, params MetadataReference[] libraries) =>
        RoslynTestUtility.CreateCompilationAt("consumer.cs", source)
            .WithAssemblyName("DeviceImportConsumer")
            .AddReferences(libraries);
}
