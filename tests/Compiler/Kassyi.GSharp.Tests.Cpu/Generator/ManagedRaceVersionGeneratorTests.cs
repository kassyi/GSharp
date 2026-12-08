using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// The copies of device functions that only report their memory accesses to the race entries compile in every dialect:
/// the copy of a function that reads through a pointer stays <c>unsafe</c>, and two overloads of one name each get a
/// copy with a site table of its own.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedRaceVersionGeneratorTests
{
    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview);

    private static string ManagedName(string function) =>
        GSharpInternalNames.ManagedVersion.MethodPrefix + "ManagedRaceVersionCase__Functions__" + function;

    private static (GeneratorRunResult Result, Compilation Output) Run(string dialect)
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(
                ("cases.cs", RoslynTestUtility.ReadTestCase("Generators/ManagedRaceVersionCases.cs")))
            .WithAssemblyName("ManagedRaceVersionTest");
        var driver = CSharpGeneratorDriver.Create(
                generators: [new GpuKernelGenerator().AsSourceGenerator()],
                additionalTexts: null,
                parseOptions: s_parseOptions,
                optionsProvider: new TestAnalyzerConfigOptionsProvider(dialect))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        return (driver.GetRunResult().Results.Single(), output);
    }

    private static string GetVersions(GeneratorRunResult result)
    {
        var sources = result.GeneratedSources
            .Where(static s => s.HintName == "ManagedRaceVersionCase__Functions.DeviceStateMachines.g.cs")
            .ToList();
        Assert.True(sources.Count == 1, string.Join(", ", result.GeneratedSources.Select(static s => s.HintName)));
        return sources[0].SourceText.ToString();
    }

    // The generated file of a struct that holds a device function
    private static string GetSourceOf(GeneratorRunResult result, string typeName) =>
        string.Concat(result.GeneratedSources
            .Where(s => s.HintName.Contains(typeName, StringComparison.Ordinal))
            .Select(static s => s.SourceText.ToString()));

    private static void AssertCompiles(GeneratorRunResult result, Compilation output)
    {
        Assert.Null(result.Exception);
        var errors = output.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString())
            .ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    // static int Get(int* p) => *p called from an unsafe kernel: the copy reads *p through the race entry and keeps unsafe
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_PointerReadingFunction_CompilesAndKeepsUnsafe(string dialect)
    {
        var (result, output) = Run(dialect);

        AssertCompiles(result, output);
        var versions = GetVersions(result);
        var declaration = CSharpSyntaxTree.ParseText(versions).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(static m => m.Identifier.ValueText == ManagedName("Get"));
        Assert.Contains(declaration.Modifiers, static m => m.IsKind(SyntaxKind.UnsafeKeyword));
        Assert.Contains("__gsharp_race_load(in *p,", versions, StringComparison.Ordinal);
    }

    // p.X = 1 and p.Y = 2 on an out struct, and ??= as the value of a return: the copies compile
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_FieldsOfAnOutStructAndNullableCoalesce_Compile(string dialect)
    {
        var (result, output) = Run(dialect);

        AssertCompiles(result, output);
        var versions = GetVersions(result);
        Assert.Contains(ManagedName("Fill"), versions, StringComparison.Ordinal);
        Assert.Contains(ManagedName("Pick"), versions, StringComparison.Ordinal);
        Assert.Contains("TwiceHit", GetSourceOf(result, "HitCounter"), StringComparison.Ordinal);
    }

    // Two overloads that both get a copy: the copies are overloads of one name, and their site tables are named apart
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_TwoOverloads_GetCopiesWithSiteTablesOfTheirOwn(string dialect)
    {
        var (result, output) = Run(dialect);

        AssertCompiles(result, output);
        var tree = CSharpSyntaxTree.ParseText(GetVersions(result));
        var copies = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(static m => m.Identifier.ValueText.StartsWith(ManagedName("Load"), StringComparison.Ordinal))
            .ToList();
        // One copy per overload, each with a name of its own
        Assert.Equal(2, copies.Select(static m => m.Identifier.ValueText).Distinct(StringComparer.Ordinal).Count());

        var fields = tree.GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>()
            .SelectMany(static f => f.Declaration.Variables)
            .Select(static v => v.Identifier.ValueText)
            .Where(static name => name.StartsWith(GSharpInternalNames.RaceAccess.SitesPrefix, StringComparison.Ordinal))
            .ToList();
        Assert.True(fields.Count >= 2, string.Join(", ", fields));
        Assert.Equal(fields.Count, fields.Distinct(StringComparer.Ordinal).Count());
    }
}
