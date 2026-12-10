using Kassyi.GSharp.Compiler.Transpiler.Helpers.StackArrays;
using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// G# keeps a local array, the stack array of a span and the storage of a <c>stackalloc</c> in a C++ array of the
/// innermost scope around it. A use that would outlive that scope is GSH0091; an array that cannot be a stack array is
/// GSH0003 (multidimensional, zero length), and an array created outside a declaration is GSH0001 (#623, Z4, Z5, Z8).
/// </summary>
[Category(TestCategory.Compiler)]
public class StackArrayDiagnosticsTests
{
    private const string Escapes = "Analyzers/StackArrays/StackArrayEscapes.cu.cs";
    private const string LambdaCaptures = "Analyzers/StackArrays/StackArrayLambdaCaptures.cu.cs";
    private const string Shapes = "Analyzers/StackArrays/StackArrayShapes.cu.cs";
    private const string MultidimensionalParameters = "Analyzers/MultidimensionalArrayParameters.cu.cs";
    private const string MultiArgumentIndexerCase = "Analyzers/MultiArgumentIndexer.cu.cs";
    private const string ArrayLikeMultidimensionalField = "Analyzers/ArrayLikeMultidimensionalField.cu.cs";
    private const string CyclicStructParameter = "Analyzers/CyclicStructParameter.cu.cs";
    private const string CollectionSpanSpread = "Analyzers/StackArrays/CollectionSpanSpreadWithBarrier.cu.cs";
    private const string RefArrayParameter = "Analyzers/StackArrays/RefArrayParameterStackArray.cu.cs";

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayThatOutlivesScope_EscapingSpan_ReportsGsh0091AtUse(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Escapes, dialect);

        Assert.Equal(
            [
                (Analyzer, 21, 16, 21, 17),
                (Analyzer, 32, 9, 32, 18),
                (Analyzer, 33, 14, 33, 19),
                (Analyzer, 42, 9, 42, 29),
                (Analyzer, 43, 9, 43, 22),
                (Analyzer, 54, 13, 54, 23),
                (Analyzer, 65, 20, 65, 41),
                (Analyzer, 78, 17, 78, 26),
                (Analyzer, 94, 26, 94, 35),
                (Analyzer, 111, 36, 111, 45),
                (Analyzer, 122, 16, 122, 24),
                (Analyzer, 133, 13, 133, 32),
                (Analyzer, 134, 13, 134, 50),
                (Analyzer, 147, 9, 147, 18),
                (Analyzer, 148, 9, 148, 22),
                (Analyzer, 159, 13, 159, 22),
                (Analyzer, 181, 13, 181, 26),
                (Analyzer, 184, 17, 184, 26),
                (Analyzer, 253, 9, 253, 23),
                (Analyzer, 254, 15, 254, 20),
                (Analyzer, 266, 13, 266, 22),
                (Analyzer, 284, 42, 284, 51),
                (Analyzer, 296, 13, 296, 34),
                (Analyzer, 313, 13, 313, 46),
                (Analyzer, 315, 13, 315, 53),
                (Analyzer, 341, 13, 341, 38),
                (Analyzer, 342, 13, 342, 39)
            ],
            diagnostics.Ranges(GSharpDiagnostics.StackArrayEscapes.Id));
    }

    // The message names the storage and the use, so that the user sees which rule applies
    [Theory]
    [InlineData("'a' cannot be returned", 21)]
    [InlineData("'a' cannot be reassigned", 32)]
    [InlineData("'a' cannot be passed by ref or out", 33)]
    [InlineData("'a' cannot be stored in a field, an element, a parameter or a ref local", 42)]
    [InlineData("'cur' cannot be assigned to a variable declared outside its scope", 54)]
    [InlineData("'stackalloc' cannot be assigned to a variable declared outside its scope", 65)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 78)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 94)]
    [InlineData("'a' cannot be passed to a call with a ref or out argument that outlives it", 111)]
    [InlineData("'a' cannot be returned", 122)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 133)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 134)]
    [InlineData("'a' cannot be stored in a field, an element, a parameter or a ref local", 147)]
    [InlineData("'a' cannot be stored in a field, an element, a parameter or a ref local", 148)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 159)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 181)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 184)]
    [InlineData("'s' cannot be reassigned", 253)]
    [InlineData("'s' cannot be passed by ref or out", 254)]
    [InlineData("'collection expression' cannot be assigned to a variable declared outside its scope", 266)]
    [InlineData("'collection expression' cannot be passed to a call with a ref or out argument that outlives it", 284)]
    [InlineData("'stackalloc' cannot be assigned to a variable declared outside its scope", 296)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 313)]
    [InlineData("'s' cannot be assigned to a variable declared outside its scope", 315)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 341)]
    [InlineData("'a' cannot be assigned to a variable declared outside its scope", 342)]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayEscape_DiagnosticMessage_NamesStorageAndUse(string messagePart, int line)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Escapes, "Cuda");

        Assert.Contains(
            diagnostics.Ranges(GSharpDiagnostics.StackArrayEscapes.Id, messagePart),
            range => range.StartLine == line);
    }

    // A lambda refers to the stack arrays it captures, so a delegate kept after their block is a use that outlives
    // them; a delegate that is returned from a lambda or passed to a call is used while the array lives
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayCapture_LambdaKeptPastBlock_ReportsGsh0091AtTheStoreOnly(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(LambdaCaptures, dialect);

        // The store of the kept lambda (19), the lambda that the lambda of the array returns (49), the lambda that a
        // lambda returns into a variable outside the block (62), and the same store in an accessor (82) and an operator
        // (101). Nothing for the lambda that is returned from a lambda while the array lives, or passed to a call
        (DiagnosticOrigin, int, int, int, int)[] expected =
            [
                (Analyzer, 19, 13, 19, 29),
                (Analyzer, 49, 20, 49, 32),
                (Analyzer, 62, 13, 62, 23),
                (Analyzer, 82, 17, 82, 33),
                (Analyzer, 101, 13, 101, 29)
            ];
        var actual = diagnostics.Ranges(GSharpDiagnostics.StackArrayEscapes.Id);

        Assert.Equal("missing lines:",
            "missing lines:" + string.Join(",", expected.Except(actual).Select(r => " " + r.Item2)));
        Assert.Equal("extra lines:",
            "extra lines:" + string.Join(",", actual.Except(expected).Select(r => " " + r.Item2)));
        Assert.Equal(expected, actual);
    }

    // The launcher gives the caller the array a ref or out parameter holds after the kernel, whose C++ scope has ended
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StackArrayEscape_AssignedToRefOrOutArrayParameter_ReportsGsh0091AtAssignment(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(RefArrayParameter, dialect);

        Assert.Equal(
            [(Analyzer, 14, 9, 14, 18), (Analyzer, 21, 9, 21, 18)],
            diagnostics.Ranges(GSharpDiagnostics.StackArrayEscapes.Id,
                "'local' cannot be stored in a field, an element, a parameter or a ref local"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultidimensionalArray_ArrayCreation_ReportsGsh0003AtCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [
                (Analyzer, 17, 20, 17, 33),
                (Analyzer, 18, 21, 18, 28)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "multidimensional array"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task DynamicStackAllocInArgument_NonConstantSize_ReportsGsh0003AtSize(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [(Analyzer, 45, 43, 45, 44)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'dynamic array size'"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task ZeroLengthArray_ArrayCreation_ReportsGsh0003AtCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [
                (Analyzer, 25, 19, 25, 29),
                (Analyzer, 26, 19, 26, 22),
                (Analyzer, 27, 19, 27, 21)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'zero-length array'"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ArrayCreatedOutsideDeclaration_HeapAllocation_ReportsGsh0001Once(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Shapes, dialect);

        Assert.Equal(
            [(Analyzer, 35, 25, 35, 35)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id));
        // The transpiler used to report GSH0003 'ArrayCreationExpression' here
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "ArrayCreationExpression"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultidimensionalArrayParameterAndField_MultidimensionalType_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(MultidimensionalParameters, dialect);

        Assert.Equal(
            [
                (Analyzer, 19, 34, 19, 41),
                (Analyzer, 21, 16, 21, 31),
                (Analyzer, 25, 36, 25, 47),
                (Analyzer, 27, 16, 27, 32),
                (Analyzer, 31, 37, 31, 43),
                (Analyzer, 31, 50, 31, 61),
                (Analyzer, 31, 67, 31, 84),
                (Analyzer, 33, 9, 33, 20),
                (Analyzer, 34, 21, 34, 31),
                (Analyzer, 34, 39, 34, 55),
                (Analyzer, 34, 63, 34, 88),
                (Analyzer, 34, 96, 34, 114)
            ],
            diagnostics.Ranges(
                GSharpDiagnostics.UnsupportedSyntax.Id,
                "multidimensional array (GPU memory is flat and linear; C# multi-dimensional arrays have heap headers and cannot be passed to device code. Use a 1D array 'T[]' and calculate the index as 'y * width + x')"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultidimensionalArrayInsideArrayLikeStructMember_NestedType_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ArrayLikeMultidimensionalField, dialect);

        Assert.Equal(
            [
                (Analyzer, 21, 37, 21, 50),
                (Analyzer, 21, 60, 21, 75)
            ],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, GpuCodeConstraints.MultidimensionalArray));
    }

    // Only the check itself: the whole analyzer run on this case still overflows in TypeLayoutCalculator (#1039)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ContainsMultidimensionalArray_CyclicStruct_TerminatesRecursionSafely()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(CyclicStructParameter));
        var cyc = compilation.GetTypeByMetadataName("Kassyi.GSharp.Tests.TestCases.Analyzers.CyclicStructParameter+Cyc");
        Assert.NotNull(cyc);

        Assert.False(GpuCodeConstraints.ContainsMultidimensionalArray(cyc));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public void MultidimensionalElementAccess_ElementAccess_FailsWithoutEmittingCommaOperator(string dialect)
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(
            RoslynTestUtility.ReadTestCase(MultidimensionalParameters),
            dialect);

        var generatedSources = string.Join("\n", output.SyntaxTrees.Select(static tree => tree.ToString()));
        Assert.DoesNotContain("[1,0]", generatedSources, StringComparison.Ordinal);
        Assert.DoesNotContain("[1,2,3]", generatedSources, StringComparison.Ordinal);
        Assert.DoesNotContain("[0,1]", generatedSources, StringComparison.Ordinal);
        Assert.Contains("(21,16): GSH0003:", generatedSources, StringComparison.Ordinal);
        Assert.Contains("(34,21): GSH0003:", generatedSources, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task MultiArgumentIndexer_IndexerSyntax_ReportedAsIndexerNotArray(string dialect)
    {
        // A user-defined indexer with two arguments would also become the C++ comma operator; the message names the
        // indexer, not a multi-dimensional array
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(MultiArgumentIndexerCase, dialect);

        Assert.Equal(
            [(Analyzer, 18, 21, 18, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "indexer with more than one argument"));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "multidimensional array"));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CollectionSpanWithSpread_BeforeBarrier_ReportsGsh0003OnceAtSpread(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(CollectionSpanSpread, dialect);

        Assert.Equal(
            [(Analyzer, 13, 24, 13, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'SpreadElement'"));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, StackArrayClassifier.SpreadElement));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.CrossBarrierRefStructProhibited.Id));

        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(CollectionSpanSpread));
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect);
        Assert.Equal([("(13,24): GSH0003", true)], KernelDiagnostics.FindStatedFailures(run));

        var expectedSyntax = dialect == "Cuda" ? "'SpreadElement'" : $"'{StackArrayClassifier.SpreadElement}'";
        var expectedMessage =
            $"#error \"\"(13,24): GSH0003: The syntax {expectedSyntax} is not supported in GSharp GPU kernels\"\"";
        Assert.Contains(
            run.Output.SyntaxTrees,
            tree => tree.ToString().Contains(expectedMessage, StringComparison.Ordinal));
    }
}
