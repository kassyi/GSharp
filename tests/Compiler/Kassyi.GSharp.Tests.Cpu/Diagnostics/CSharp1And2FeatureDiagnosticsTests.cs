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
        AssertTestCaseIsValidCSharp();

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
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 56, 27, 56, 48)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id).OnLines(56));
    }

    // Equals, GetHashCode and CompareTo on an int: GSH0109 at each call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ObjectMethodsOnInt_EqualsHashCodeAndCompareTo_ReportsGsh0109AtEachCall(string dialect)
    {
        AssertTestCaseIsValidCSharp();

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
        AssertTestCaseIsValidCSharp();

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
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 81, 45, 81, 57)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'SizeOfExpression'"));
    }

    // Iterator shapes: an iterator that returns IEnumerator<int> and a generic iterator are GSH0070 at the method name;
    // an IEnumerable<int> that is an array and not an iterator is GSH0004 at the method name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task IteratorShapes_EnumeratorGenericAndArrayAsEnumerable_ReportsGsh0070AndGsh0004(string dialect)
    {
        AssertTestCaseIsValidCSharp();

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
        AssertTestCaseIsValidCSharp();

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
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 127, 74, 127, 77), (Analyzer, 127, 85, 127, 90)],
            diagnostics.Ranges(GSharpDiagnostics.DeviceFunctionNotExported.Id, "'KeyValuePair'"));
    }

    // yield in a [GpuKernel]: GSH0046 at the statement and GSH0004 at the method name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task YieldInKernel_KernelThatReturnsIEnumerable_ReportsGsh0046AndGsh0004(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 132, 13, 132, 31)],
            diagnostics.Ranges(GSharpDiagnostics.AsyncYieldInKernelProhibited.Id));
        Assert.Equal(
            [(Analyzer, 130, 40, 130, 53)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "'YieldInKernel'"));
    }

    // Reading the static field of a generic struct: GSH0065 at the access, as it lives in host memory
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StaticFieldOfGenericStruct_ReadInADeviceFunction_ReportsGsh0065(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 136, 57, 136, 81)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'GenericHolder.Count'"));
    }

    // A mutable static field of the kernel class: GSH0065 at the read
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MutableStaticField_ReadInADeviceFunction_ReportsGsh0065(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 240, 51, 240, 60)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'CSharp1And2Forms.s_counter'"));
    }

    // An array of arrays: the creation of an inner array is GSH0001
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task JaggedArray_InnerArrayCreation_ReportsGsh0001(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 142, 23, 142, 33)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id).OnLines(142));
    }

    // Enum.ToString: GSH0002 (a string) and GSH0109 (no device implementation) at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task EnumToString_NameOfAnEnumValue_ReportsGsh0002AndGsh0109(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 150, 20, 150, 32)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id).OnLines(150));
        Assert.Equal(
            [(Analyzer, 150, 20, 150, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Enum.ToString()'"));
    }

    // try / catch and try / finally in an iterator: GSH0038 at the try keyword and GSH0003 at the statement
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TryStatement_TryCatchAndTryFinallyInAnIterator_ReportsGsh0038AndGsh0003(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 156, 13, 156, 16)],
            diagnostics.Ranges(GSharpDiagnostics.ExceptionHandlingInKernelProhibited.Id));
        Assert.Equal(
            [(Analyzer, 156, 13, 163, 14), (Analyzer, 169, 13, 176, 14)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'TryStatement'"));
    }

    // A struct that overrides ToString, Equals and GetHashCode, called directly: GSH0107 at each call (and GSH0002 for the string)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StructObjectOverrides_ToStringEqualsAndGetHashCode_ReportsGsh0107AtEachCall(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 182, 20, 182, 32), (Analyzer, 182, 43, 182, 54), (Analyzer, 182, 66, 182, 81)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id).OnLines(182));
        Assert.Equal(
            [(Analyzer, 182, 20, 182, 32)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id).OnLines(182));
    }

    // A device function that returns a delegate: GSH0004 at the method name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DelegateReturn_DeviceFunctionReturningAClosure_ReportsGsh0004(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 186, 38, 186, 47)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "'MakeAdder'"));
    }

    // typeof(int) == typeof(long): GSH0060 at the operator of Type
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task TypeComparison_TypeofEquality_ReportsGsh0060AtTheOperator(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 189, 59, 189, 61)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id));
    }

    // Boxing an int into object and testing it: GSH0003 at the type and at the test
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Boxing_IntToObjectAndTypeTest_ReportsGsh0003(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 194, 13, 194, 19)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'type object, Delegate"));
        Assert.Equal(
            [(Analyzer, 195, 20, 195, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'type test or 'as' conversion"));
    }

    // A string local initialised by a concatenation: GSH0002 at the type
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StringConcatenation_StringPlusInt_ReportsGsh0002(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 201, 13, 201, 19)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id).OnLines(201));
    }

    // decimal: GSH0003 at the type and at the literal
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DecimalValue_TypeAndLiteral_ReportsGsh0003(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 206, 23, 206, 30), (Analyzer, 206, 54, 206, 56)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'decimal'"));
    }

    // new of a class: GSH0001 at the expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ClassInstance_NewOfAClass_ReportsGsh0001(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 211, 24, 211, 36), (Analyzer, 250, 54, 250, 67)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id).OnLines(211, 250));
    }

    // Combining delegates with += (a local and an event): GSH0003 at the statement
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MulticastDelegate_PlusEqualsAndEventSubscription_ReportsGsh0003(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 219, 13, 219, 24), (Analyzer, 227, 13, 227, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'delegate combination"));
    }

    // A struct with a field-like event: GSH0078 at the local that holds it
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StructEvent_EventDeclaredInAStruct_ReportsGsh0078(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 226, 13, 226, 16)],
            diagnostics.Ranges(GSharpDiagnostics.StructLayoutNotRepresentable.Id));
    }

    // A DllImport method called from device code: GSH0107 at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExternalCall_DllImportMethod_ReportsGsh0107(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 237, 45, 237, 66)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "'CSharp1And2Forms.GetCurrentProcessId'"));
    }

    // A struct converted to its interface and called through it: GSH0107 at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InterfaceCall_StructConvertedToItsInterface_ReportsGsh0107(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 246, 20, 246, 28)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "'IAdd.Add'"));
    }

    // An instance device function of a class: GSH0066 at the method name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AbstractDispatch_InstanceDeviceFunctionOnAClass_ReportsGsh0066(string dialect)
    {
        AssertTestCaseIsValidCSharp();

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 310, 29, 310, 34)],
            diagnostics.Ranges(GSharpDiagnostics.InstanceDeviceFunctionNotSupported.Id));
    }
}

internal static class CSharp1And2RangeExtensions
{
    // The ranges that start on one of the given lines, for an ID that the test case reports on several lines
    public static IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)> OnLines(
        this IReadOnlyList<(DiagnosticOrigin Origin, int StartLine, int StartColumn, int EndLine, int EndColumn)> ranges,
        params int[] lines) =>
        ranges.Where(r => lines.Contains(r.StartLine)).ToList();
}
