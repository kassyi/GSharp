using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The <c>Add</c> that C# calls for an element of a collection expression, or of a collection initializer, takes part
/// in the analyses like a written call of it (#1984): what it writes through its argument counts for the uniformity
/// of memory, and it may not write a <c>[GpuReadOnly]</c> array.
/// </summary>
[Category(TestCategory.Compiler)]
public class CollectionExpressionAddAnalysisDiagnosticsTests
{
    private const string TestCase = "Diagnostics/CollectionExpressionAddAnalyses.cu.cs";

    // Lines 45 and 72: the barrier whose condition reads what the Add wrote; line 58: an Add that writes no memory;
    // line 120: the Add stores the thread index in the collection, which the condition reads
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task BarrierUniformity_AddWritesAnArray_ReportsGsh0083AtTheBarrier(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 45, 13, 45, 30), (Analyzer, 72, 13, 72, 30), (Analyzer, 120, 13, 120, 30)],
            diagnostics.Ranges(GSharpDiagnostics.LaunchDependentDivergentBarrier.Id));
    }

    // Line 83: an element of a collection expression; line 91: an element of a collection initializer; line 99: an Add
    // that does not write
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ReadOnlyArray_PassedToAWritingAdd_ReportsGsh0118AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 83, 30, 83, 31), (Analyzer, 91, 39, 91, 40)],
            diagnostics.Ranges(GSharpDiagnostics.ReadOnlyArrayWritten.Id));
    }

    // Line 108: ImmutableArray<T>.Add is a BCL method with no device form, called for the element of the initializer
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UnmappedBclAdd_InitializerElement_ReportsGsh0109AtTheElement(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 108, 74, 108, 82)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "Add"));
    }
}
