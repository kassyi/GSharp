using System;
using System.Linq;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Diagnostics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

public class SharedMemoryTypeKeyScopeAnalyzerTests : TranspilerTestBase
{
    private const string OutsideScope = "Analyzers/SharedMemoryTypeKeyScope/TypeKeyedUseOutsideScopeKernels.cu.cs";
    private const string InScope = "Analyzers/SharedMemoryTypeKeyScope/TypeKeyedUseInScopeKernels.cu.cs";

    private const string OperatorOutsideScope =
        "Analyzers/SharedMemoryTypeKeyScope/TypeKeyedOperatorOutsideScopeKernels.cu.cs";

    private const string OperatorInScope = "Analyzers/SharedMemoryTypeKeyScope/TypeKeyedOperatorInScopeKernels.cu.cs";

    private static readonly SharedMemoryTypeKeyScopeAnalyzer s_analyzer = new();

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task TypeKeyedUses_OutsideTheScopeOfTheirClosedStruct_ReportCURI0128()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(OutsideScope, s_analyzer)
                                                   .WithDialect("Cpu")
                                                   .GetDiagnosticsAsync();

        // In order: the other closed type in a getter, a method, an initializer in a method, a member named alone in a
        // device function, another struct's getter, five calls of a device function from members that run as written,
        // an initializer and a deconstruction of two closed types, and four more calls: behind 511 generic functions,
        // through a type parameter, and behind two searches that only the limits end; last, a collection expression
        // whose constructor reaches a declaration
        // mutant: no AnalyzeCall (the five calls are missing)
        Assert.All(diagnostics, diagnostic => Assert.Equal("CURI0128", diagnostic.Id));
        Assert.Equal(
            [
                "030:20-030:31", "035:26-035:31", "038:54-038:94", "042:34-042:39",
                "055:20-055:30", "065:48-065:56", "067:58-067:69", "069:56-069:70",
                "071:56-071:77", "073:56-073:67", "128:20-128:90", "139:9-139:45",
                "170:64-170:72", "172:66-172:96",
                "174:65-174:81", "176:63-176:77", "258:53-258:55"
            ],
            diagnostics.Select(diagnostic => Describe(diagnostic)).OrderBy(line => line, StringComparer.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task TypeKeyedUses_InTheScopeOfTheirClosedStruct_HaveNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer(InScope, s_analyzer)
                               .WithDialect("Cpu")
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task TypeKeyedOperators_WithoutAnExpressionToWrap_ReportCURI0128()
    {
        var diagnostics = await GeneratorTestRunner.TestAnalyzer(OperatorOutsideScope, s_analyzer)
                                                   .WithDialect("Cpu")
                                                   .GetDiagnosticsAsync();

        // In order: a conversion in the operator of another closed struct, a foreach element, a ref struct result and
        // a spread element
        // mutant: no operation action (all four are missing); no spread row (the last is missing)
        Assert.All(diagnostics, diagnostic => Assert.Equal("CURI0128", diagnostic.Id));
        Assert.Equal(
            [
                "029:22-029:32", "067:9-070:10", "082:38-082:42", "091:23-091:33"
            ],
            diagnostics.Select(diagnostic => Describe(diagnostic)).OrderBy(line => line, StringComparer.Ordinal));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task TypeKeyedOperators_InTheScopeOfTheirClosedStruct_HaveNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer(OperatorInScope, s_analyzer)
                               .WithDialect("Cpu")
                               .ReportsNoDiagnosticsAsync();
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task TypeKeyedUses_CudaOnlyProject_HaveNoDiagnostics()
    {
        await GeneratorTestRunner.TestAnalyzer(OutsideScope, s_analyzer).ReportsNoDiagnosticsAsync();
    }

    // line:column-line:column of the report
    private static string Describe(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        return $"{span.StartLinePosition.Line + 1:D3}:{span.StartLinePosition.Character + 1}-" +
               $"{span.EndLinePosition.Line + 1:D3}:{span.EndLinePosition.Character + 1}";
    }
}
