using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# 1 and 2 forms that device code reports instead of building: each is reported at the construct by the analyzer
/// in both dialects. The expected ranges are (start line, start column, end line, end column) in
/// <c>CSharp1And2Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp1And2FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp1And2Forms.cs";

    // The test case must be valid C#: only G# rejects these forms
    private static void AssertTestCaseIsValidCSharp()
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // GetLength, LongLength and Rank of an array: GSH0003 at each member access
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ArrayMembers_GetLengthLongLengthAndRank_ReportsGsh0003AtEachAccess(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 34, 21, 34, 35)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'Method 'Array.GetLength''"));
        Assert.Equal(
            [(Analyzer, 35, 23, 35, 35)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'Property 'Array.LongLength''"));
        Assert.Equal(
            [(Analyzer, 36, 18, 36, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'Property 'Array.Rank''"));
    }

    // A rectangular array (new int[2, 3]) read by foreach: GSH0003 at the array creation
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RectangularArray_CreationAndForeach_ReportsGsh0003AtTheCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 43, 27, 43, 40)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'multidimensional array"));
    }

    // A delegate creation expression (new Transform(Square)): GSH0001 at the expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateCreation_NewWithAMethodGroup_ReportsGsh0001AtTheExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 56, 27, 56, 48)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id));
    }

    // Equals, GetHashCode and CompareTo on an int: GSH0109 at each call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectMethodsOnInt_EqualsHashCodeAndCompareTo_ReportsGsh0109AtEachCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 63, 21, 63, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'int.Equals(int)'"));
        Assert.Equal(
            [(Analyzer, 64, 18, 64, 33)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'int.GetHashCode()'"));
        Assert.Equal(
            [(Analyzer, 65, 18, 65, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'int.CompareTo(int)'"));
    }

    // switch on a string parameter: GSH0003 at each case label
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SwitchOnString_StringCaseLabels_ReportsGsh0003AtEachLabel(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 74, 22, 74, 25), (Analyzer, 75, 22, 75, 25)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'case value that is not an integer, char, bool or enum constant"));
    }

    // sizeof of a struct: GSH0003 at the expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SizeOfStruct_SizeOfExpression_ReportsGsh0003AtTheExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 81, 45, 81, 57)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'SizeOfExpression'"));
    }

    // Iterator shapes: an iterator that returns IEnumerator<int> and a generic iterator are GSH0070 at the method name;
    // an IEnumerable<int> that is an array and not an iterator is GSH0004 at the return type
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IteratorShapes_EnumeratorGenericAndArrayAsEnumerable_ReportsGsh0070AndGsh0004(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 84, 40, 84, 58)],
            diagnostics.Ranges(GSharpDiagnostics.IteratorShapeNotSupported.Id, "'EnumeratorIterator'"));
        Assert.Equal(
            [(Analyzer, 93, 38, 93, 53)],
            diagnostics.Ranges(GSharpDiagnostics.IteratorShapeNotSupported.Id, "'GenericIterator'"));
        Assert.Equal(
            [(Analyzer, 99, 40, 99, 57)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "'ArrayAsEnumerable'"));
    }

    // foreach over a struct with a GetEnumerator pattern is GSH0007 at the loop; GetEnumerator called by hand is GSH0019
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StructEnumerator_ForeachAndManualGetEnumerator_ReportsGsh0007AndGsh0019(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 105, 13, 108, 14)],
            diagnostics.Ranges(GSharpDiagnostics.ForeachNotSupported.Id, "'ForeachOverStructEnumerator'"));
        Assert.Equal(
            [(Analyzer, 116, 34, 116, 56)],
            diagnostics.Ranges(GSharpDiagnostics.ManualEnumeratorNotSupported.Id));
    }

    // KeyValuePair<int, int>: GSH0088 at each member read, as its device code export holds no record of it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task KeyValuePair_KeyAndValueOfAParameter_ReportsGsh0088AtEachMember(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 127, 74, 127, 77), (Analyzer, 127, 85, 127, 90)],
            diagnostics.Ranges(GSharpDiagnostics.DeviceFunctionNotExported.Id, "'KeyValuePair'"));
    }

    // yield in a [GpuKernel]: GSH0046 at the statement and GSH0004 at the return type
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task YieldInKernel_KernelThatReturnsIEnumerable_ReportsGsh0046AndGsh0004(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 132, 13, 132, 31)],
            diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id));
        Assert.Equal(
            [(Analyzer, 130, 40, 130, 53)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "'YieldInKernel'"));
    }
}
