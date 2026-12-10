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

    private static readonly string[] s_outcomes = ["matched", "mismatched", "legacyFailed", "unobservable"];

    private static string[] Header(IrBodyRoute route) =>
    [
        "The expressions of the IR corpus (the files of TestCases/ and every kernel file) that the C++ writer of",
        $"{route} supports, spelled from the IR and by the syntax route, and compared, per method and key.",
        "IrCppSpellingTests builds the lines again on every run and fails on any difference; a received file goes",
        "to tmp/. A pull request that adds or changes a method changes the lines of that method only. The totals per",
        "key (compared, matched, legacyFailed, unobservable) are in the test output, not here.",
        "",
        "The file is nested: a mapping per source file (relative to tests/Compiler/Kassyi.GSharp.Tests.Shared), in it",
        "a mapping per method (the containing type and the method; methods of a file with the same name share one",
        "entry), in it one line per key, written Node/Form (the route is the one of the file name), with the outcomes",
        "of the expressions of that key in the method and how many each has. An outcome with no expression, and a key",
        "with none, are not written.",
        "",
        "  matched:       expressions spelled both ways whose two texts are the same",
        "  mismatched:    expressions spelled both ways whose two texts differ (the tests below fail on any)",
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

    private static readonly Lazy<CorpusSpelling> s_corpus = new(static () => ScanCorpus(new StandardCppDialect()));

    private static readonly Lazy<CorpusSpelling> s_cudaCorpus = new(static () => ScanCorpus(new GSharpCudaDialect()));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_Corpus_MatchesTheExpectedFile()
    {
        var corpus = s_corpus.Value;
        var rendered = corpus.Counts.Render(Header(IrBodyRoute.NativePlain));
        output.WriteLine(Totals(corpus, IrBodyRoute.NativePlain));

        IrExpectedFiles.AssertMatches(ExpectedFile, rendered, output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_CudaCorpus_MatchesTheExpectedFile()
    {
        var corpus = s_cudaCorpus.Value;
        var rendered = corpus.Counts.Render(Header(IrBodyRoute.Cuda));
        output.WriteLine(Totals(corpus, IrBodyRoute.Cuda));

        IrExpectedFiles.AssertMatches(CudaExpectedFile, rendered, output);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_CudaSupportedKeys_AreSpelledAlikeByBothRoutes()
    {
        var report = s_cudaCorpus.Value.Report;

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
        var report = s_cudaCorpus.Value.Report;
        var found = report.Keys.SingleOrDefault(candidate => candidate.ToString() == key);

        Assert.NotEqual(default, found);
        Assert.True(report.Compared(found) >= 1, key + " was never compared");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Spelling_SupportedKeys_AreSpelledAlikeByBothRoutes()
    {
        var report = s_corpus.Value.Report;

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
        var report = s_corpus.Value.Report;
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

    private static CorpusSpelling ScanCorpus(ITranspilerDialect dialect)
    {
        var total = new IrSpellingReport();
        var counts = new IrNestedCorpusCounts(s_outcomes);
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
                        var report = IrCppSpellingComparer.Compare(compilation, symbol, dialect);
                        AddCounts(counts, IrCoverageInputs.Locate(tree, symbol), report);
                        local.Add(report);
                    }
                }
            }

            lock (gate)
            {
                total.Add(local);
            }
        }, everyKernelFile: true);
        return new CorpusSpelling(total, counts);
    }

    // The key without its route, which the name of the file says. A compared expression is matched or mismatched, so
    // the two add up to the compared count of the old table
    private static void AddCounts(IrNestedCorpusCounts counts, IrCorpusMethod method, IrSpellingReport report)
    {
        foreach (var key in report.Keys)
        {
            var name = key.Kind + "/" + key.Shape;
            counts.Add(method, name, "matched", report.Matched(key));
            counts.Add(method, name, "mismatched", report.Compared(key) - report.Matched(key));
            counts.Add(method, name, "legacyFailed", report.LegacyFailures(key));
            counts.Add(method, name, "unobservable", report.Unobservable(key));
        }
    }

    // The totals per key over the whole corpus, for the test output, summed from the lines of the expected file: the
    // table the file held before it was split per method
    private static string Totals(CorpusSpelling corpus, IrBodyRoute route)
    {
        var counts = corpus.Counts;
        var lines = new List<string> { "keys:" };
        lines.AddRange(counts.Keys().Select(key =>
            $"  - {{key: \"{route}:{key}\", compared: {counts.Sum(key, "matched") + counts.Sum(key, "mismatched")}, " +
            $"matched: {counts.Sum(key, "matched")}, legacyFailed: {counts.Sum(key, "legacyFailed")}, " +
            $"unobservable: {counts.Sum(key, "unobservable")}}}"));
        return string.Join("\n", lines) + "\n";
    }

    // The scan of a corpus: the merged report the assertions read and the per-method counts of the expected file
    private sealed record CorpusSpelling(IrSpellingReport Report, IrNestedCorpusCounts Counts);
}
