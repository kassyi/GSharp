#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrBodyLoweringTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The text the IR writer gives each expression it supports, against the text of the syntax route for the same
/// expression (<c>IrCppSpelling.NativePlain.expected.yml</c>). A form is supported only when every expression of its
/// key is spelled alike.
/// </summary>
/// <remarks>
/// The key <c>IrConstant/Null</c> is not compared with the syntax route, which spells <c>null</c>, <c>default</c>,
/// <c>default(T)</c> and <c>(T)null</c> differently although the IR holds them as one constant. It is compared with
/// the rule by type that the writer also implements, so its count checks the spelling of the type only. The real checks
/// of null are the <c>NullSpelling</c> difference of <c>IrCppRouteTests</c> and the native run of
/// <c>IrNullSpellingTests</c>.
/// </remarks>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class IrCppSpellingTests(ITestOutputHelper output)
{
    private const string ExpectedFile = "IrCppSpelling.NativePlain.expected.yml";
    private const string CudaExpectedFile = "IrCppSpelling.Cuda.expected.yml";

    private static string[] Header(IrBodyRoute route) =>
    [
        "The expressions of the IR corpus (the files of TestCases/ and every kernel file) that the C++ writer of",
        $"{route} supports, spelled from the IR and by the syntax route, and compared. IrCppSpellingTests",
        "builds the tables again on every run and fails on any difference; a received file goes to tmp/.",
        "",
        "  compared:      expressions spelled both ways",
        "  matched:       of them, the expressions whose two texts are the same",
        "  legacyFailed:  expressions the syntax route threw on (not compared)",
        "  unobservable:  expressions the syntax route writes only together with what is around them, such as the",
        "                 operand of a user-defined conversion, and expressions with an operand below them that the",
        "                 writer has no row for yet (not compared)",
        "",
        "  IrConstant/Null is the exception: it is NOT compared with the syntax route, which spells null, default,",
        "  default(T) and (T)null differently while the IR holds them as one constant. It is compared with the rule by",
        "  type that the writer implements too (the empty view for an array, the zero value for any other type), so",
        "  its counts can only fail on the spelling of the type. The real checks of null are the NullSpelling",
        $"  difference in IrCppRouteDifferences.{route}.expected.yml and the native run of IrNullSpellingTests."
    ];

    private static readonly Lazy<IrSpellingReport> s_report = new(static () => ScanCorpus(new StandardCppDialect()));

    private static readonly Lazy<IrSpellingReport> s_cudaReport = new(static () => ScanCorpus(new GSharpCudaDialect()));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_Corpus_MatchesTheExpectedFile()
    {
        var rendered = Render(s_report.Value, IrBodyRoute.NativePlain);
        output.WriteLine(rendered);

        IrExpectedFiles.AssertMatches(ExpectedFile, rendered, output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_CudaCorpus_MatchesTheExpectedFile()
    {
        var rendered = Render(s_cudaReport.Value, IrBodyRoute.Cuda);
        output.WriteLine(rendered);

        IrExpectedFiles.AssertMatches(CudaExpectedFile, rendered, output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_CudaSupportedKeys_AreSpelledAlikeByBothRoutes()
    {
        var report = s_cudaReport.Value;

        Assert.NotEmpty(report.Keys);
        var differing = report.Keys
            .Where(key => report.Matched(key) != report.Compared(key))
            .Select(static key => key.ToString())
            .ToArray();
        Assert.True(differing.Length == 0,
            "Not spelled alike: " + string.Join(", ", differing) + "\n" + string.Join("\n",
                report.Mismatches.Select(static mismatch =>
                    $"{mismatch.Key} in {mismatch.Method}: syntax '{mismatch.Legacy}', IR '{mismatch.Ir}'")));
    }

    // IrConversion/Transparent is not listed: an implicit conversion is a synthesized node, which the comparison
    // skips by construction, so it is never compared here (IrCppOperatorWriterTests spells it)
    [Theory]
    [InlineData("Cuda:IrConstant/Literal")]
    [InlineData("Cuda:IrConstant/Value")]
    [InlineData("Cuda:IrConstant/Null")]
    [InlineData("Cuda:IrVariableReference/Local")]
    [InlineData("Cuda:IrVariableReference/Parameter")]
    [InlineData("Cuda:IrUnary/Folded")]
    [InlineData("Cuda:IrUnary/Helper")]
    [InlineData("Cuda:IrUnary/Plain")]
    [InlineData("Cuda:IrBinary/Folded")]
    [InlineData("Cuda:IrBinary/Helper")]
    [InlineData("Cuda:IrBinary/Shift")]
    [InlineData("Cuda:IrBinary/Promoted")]
    [InlineData("Cuda:IrBinary/Plain")]
    [InlineData("Cuda:IrLogical/Logical")]
    [InlineData("Cuda:IrConditional/Plain")]
    [InlineData("Cuda:IrConversion/Cast")]
    [InlineData("Cuda:IrConversion/FloatToInteger")]
    [InlineData("Cuda:IrConversion/Folded")]
    [InlineData("Cuda:IrVariableReference/RefParameter")]
    [InlineData("Cuda:IrBinary/FoldedBool")]
    [InlineData("Cuda:IrBinary/FloatingRemainder")]
    [InlineData("Cuda:IrBinary/NarrowEnum")]
    [InlineData("Cuda:IrUnary/NarrowEnum")]
    [InlineData("Cuda:IrUnary/Promoted")]
    [InlineData("Cuda:IrConditional/Promoted")]
    [Scenario(TestScenario.Boundary)]
    public void Spelling_CudaCorpus_ReachesTheKey(string key)
    {
        var report = s_cudaReport.Value;
        var found = report.Keys.SingleOrDefault(candidate => candidate.ToString() == key);

        Assert.NotEqual(default, found);
        Assert.True(report.Compared(found) >= 1, key + " was never compared");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_SupportedKeys_AreSpelledAlikeByBothRoutes()
    {
        var report = s_report.Value;

        Assert.NotEmpty(report.Keys);
        var differing = report.Keys
            .Where(key => report.Matched(key) != report.Compared(key))
            .Select(static key => key.ToString())
            .ToArray();
        Assert.True(differing.Length == 0,
            "Not spelled alike: " + string.Join(", ", differing) + "\n" + string.Join("\n",
                report.Mismatches.Select(static mismatch =>
                    $"{mismatch.Key} in {mismatch.Method}: syntax '{mismatch.Legacy}', IR '{mismatch.Ir}'")));
    }

    // IrConversion/Transparent is not listed: an implicit conversion is a synthesized node, which the comparison
    // skips by construction, so it is never compared here (IrCppOperatorWriterTests spells it)
    [Theory]
    [InlineData("NativePlain:IrConstant/Literal")]
    [InlineData("NativePlain:IrConstant/Value")]
    [InlineData("NativePlain:IrConstant/Null")]
    [InlineData("NativePlain:IrVariableReference/Local")]
    [InlineData("NativePlain:IrVariableReference/Parameter")]
    [InlineData("NativePlain:IrUnary/Folded")]
    [InlineData("NativePlain:IrUnary/Helper")]
    [InlineData("NativePlain:IrUnary/Plain")]
    [InlineData("NativePlain:IrBinary/Folded")]
    [InlineData("NativePlain:IrBinary/Helper")]
    [InlineData("NativePlain:IrBinary/Shift")]
    [InlineData("NativePlain:IrBinary/Promoted")]
    [InlineData("NativePlain:IrBinary/Plain")]
    [InlineData("NativePlain:IrLogical/Logical")]
    [InlineData("NativePlain:IrConditional/Plain")]
    [InlineData("NativePlain:IrConversion/Cast")]
    [InlineData("NativePlain:IrConversion/FloatToInteger")]
    [InlineData("NativePlain:IrConversion/Folded")]
    [InlineData("NativePlain:IrVariableReference/RefParameter")]
    [InlineData("NativePlain:IrBinary/FoldedBool")]
    [InlineData("NativePlain:IrBinary/FloatingRemainder")]
    [InlineData("NativePlain:IrBinary/NarrowEnum")]
    [InlineData("NativePlain:IrUnary/NarrowEnum")]
    [InlineData("NativePlain:IrUnary/Promoted")]
    [InlineData("NativePlain:IrConditional/Promoted")]
    [Scenario(TestScenario.Boundary)]
    public void Spelling_Corpus_ReachesTheKey(string key)
    {
        var report = s_report.Value;
        var found = report.Keys.SingleOrDefault(candidate => candidate.ToString() == key);

        Assert.NotEqual(default, found);
        Assert.True(report.Compared(found) >= 1, key + " was never compared");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Compare_CudaDialect_SpellsOnTheRouteOfTheDialect()
    {
        var compilation = IrTestCases.Compile(DeviceFunctionCases);
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "Declarations");

        var report = IrCppSpellingComparer.Compare(compilation, method, new GSharpCudaDialect());

        Assert.NotEmpty(report.Keys);
        Assert.All(report.Keys, static key => Assert.Equal(IrBodyRoute.Cuda, key.Route));
    }

    private static IrSpellingReport ScanCorpus(ITranspilerDialect dialect)
    {
        var total = new IrSpellingReport();
        var gate = new object();
        IrCoverageInputs.ForEach((compilation, trees) =>
        {
            var local = new IrSpellingReport();
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is { } symbol && GpuExecutionSpace.IsGpuFunction(symbol) &&
                        !GenericDefinitions.IsLeftOut(symbol, compilation) && declaration.HasBody())
                    {
                        local.Add(IrCppSpellingComparer.Compare(compilation, symbol, dialect));
                    }
                }
            }

            lock (gate)
            {
                total.Add(local);
            }
        }, everyKernelFile: true);
        return total;
    }

    private static string Render(IrSpellingReport report, IrBodyRoute route)
    {
        var lines = new List<string>();
        lines.AddRange(Header(route).Select(static line => line.Length == 0 ? "#" : "# " + line));
        lines.Add("keys:");
        lines.AddRange(report.Keys.Select(key =>
            $"  - {{key: \"{key}\", compared: {report.Compared(key)}, matched: {report.Matched(key)}, " +
            $"legacyFailed: {report.LegacyFailures(key)}, unobservable: {report.Unobservable(key)}}}"));
        return string.Join("\n", lines) + "\n";
    }
}
