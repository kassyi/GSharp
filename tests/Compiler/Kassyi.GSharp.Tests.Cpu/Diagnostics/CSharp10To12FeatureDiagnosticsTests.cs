using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# 10 to 12 forms that device code reports instead of building: each is reported at the construct by the analyzer
/// in both dialects. The expected ranges are (start line, start column, end line, end column) in
/// <c>CSharp10To12Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp10To12FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp10To12Forms.cs";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CSharp10To12Forms_CompiledAsCSharp_HasNoCompilerErrors()
    {
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);

        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // record struct == and != are user-defined operators (GSH0060) and Equals is not compiled (GSH0107); a readonly record struct reports the same
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordStructEquality_EqualityOperatorsAndEquals_ReportsGsh0060AndGsh0107(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 142, 23, 142, 25)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Equality' of 'FeatureRecordPoint"));
        Assert.Equal(
            [(Analyzer, 142, 42, 142, 44)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Inequality"));
        Assert.Equal(
            [(Analyzer, 151, 22, 151, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Equality' of 'FeatureReadonlyRecordPoint"));
        Assert.Equal(
            [(Analyzer, 142, 60, 142, 71)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "FeatureRecordPoint.Equals"));
    }

    // GetHashCode of a record struct is written by the compiler and not compiled for the GPU: GSH0107
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordStructHashCode_GetHashCode_ReportsGsh0107(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 159, 20, 159, 35)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "FeatureRecordPoint.GetHashCode"));
    }

    // var (a, b) = p on a record struct is a deconstruction of a value that is not a tuple literal: GSH0003 at the deconstructed value p
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordStructDeconstruct_DeconstructionDeclaration_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 167, 26, 167, 27)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "deconstruction of a value that is not a tuple literal"));
    }

    // an extended property pattern (In.A) is a property pattern: GSH0003 for is, a switch statement label and a switch expression arm
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExtendedPropertyPattern_IsSwitchStatementAndSwitchExpression_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 177, 17, 177, 35), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 180, 17, 180, 34), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "CasePatternSwitchLabel"));
        Assert.Contains((Analyzer, 186, 17, 186, 30), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
    }

    // list and slice patterns on an array, a Span and a string parameter: GSH0003 for is, a switch statement label and a switch expression arm
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ListPattern_IsSwitchStatementAndSwitchExpression_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 198, 17, 198, 36), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 199, 17, 199, 36), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 200, 17, 200, 45), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 228, 49, 228, 63), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 213, 17, 213, 30), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "CasePatternSwitchLabel"));
        Assert.Contains((Analyzer, 108, 13, 108, 15), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
        Assert.Contains((Analyzer, 109, 13, 109, 20), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
        Assert.Contains((Analyzer, 110, 13, 110, 31), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "Switch expression patterns other than constant and discard"));
    }

    // a constant string pattern on a ReadOnlySpan<char>: GSH0003 for is, and for a case label that cannot name a C++ case
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConstantStringPattern_ReadOnlySpanOfChar_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 236, 17, 236, 27), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Equal(
            [(Analyzer, 239, 22, 239, 27)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "case value that is not an integer, char, bool or enum constant"));
    }

    // an interpolated string converted to a handler struct: GSH0003 at the interpolated string
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InterpolatedStringHandler_HandlerArgument_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 249, 24, 249, 43)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "InterpolatedStringExpression"));
    }

    // T.Make(v) and T.Id in a generic device function: the function is not compiled (GSH0123) and the static property lives in host memory (GSH0065)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StaticAbstractMember_ThroughTypeParameter_ReportsGsh0123AndGsh0065(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 122, 27, 122, 37)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "UseFactory"));
        Assert.Equal(
            [(Analyzer, 126, 30, 126, 34)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "IFeatureFactory.Id"));
    }

    // a generic device function constrained to INumber<T>: not compiled (GSH0123), a T result (GSH0004), T.Zero (GSH0065) and + on T (GSH0060)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericMathConstraint_INumberDeviceFunction_ReportsGsh0123Gsh0004Gsh0065AndGsh0060(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 114, 25, 114, 30)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "SumTo"));
        Assert.Equal(
            [(Analyzer, 114, 25, 114, 30)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "SumTo"));
        Assert.Equal(
            [(Analyzer, 117, 21, 117, 27)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "INumberBase.Zero"));
        Assert.Contains((Analyzer, 118, 24, 118, 25), diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Addition"));
    }

    // int.Abs, int.Clamp, uint.PopCount and uint.RotateLeft have no implementation in the dialect: GSH0109 at each call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task GenericMathStatics_PrimitiveMembers_ReportsGsh0109AtEachCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 272, 20, 272, 30)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "int.Abs(int)"));
        Assert.Equal(
            [(Analyzer, 272, 33, 272, 52)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "int.Clamp(int, int, int)"));
        Assert.Equal(
            [(Analyzer, 272, 60, 272, 76)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "uint.PopCount(uint)"));
        Assert.Equal(
            [(Analyzer, 272, 84, 272, 105)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "uint.RotateLeft(uint, int)"));
    }

    // user-defined +, checked +, >>> and << with a struct count are GSH0060; checked(a + b) is GSH0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UserOperators_PlainCheckedUnsignedShiftAndRelaxedShift_ReportsGsh0060AndGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 281, 25, 281, 26), diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_Addition"));
        Assert.Equal(
            [(Analyzer, 282, 29, 282, 32)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_UnsignedRightShift"));
        Assert.Equal(
            [(Analyzer, 283, 26, 283, 28)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_LeftShift"));
        Assert.Equal(
            [(Analyzer, 284, 35, 284, 36)],
            diagnostics.Ranges(GSharpDiagnostics.UserDefinedOperatorNotSupported.Id, "op_CheckedAddition"));
        Assert.Equal(
            [(Analyzer, 284, 25, 284, 39)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "CheckedExpression"));
    }

    // a ref struct with a ref field kept across Gpu.SyncThreads(): GSH0039 at the variable
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RefStructAcrossBarrier_RefFieldHolder_ReportsGsh0039AtTheDeclaration(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 293, 17, 293, 23)],
            diagnostics.Ranges(GSharpDiagnostics.CrossBarrierRefStructProhibited.Id, "holder"));
    }

    // b[^1] on an [InlineArray] struct is GSH0003; the ReadOnlySpan<int> made from it and kept across a barrier is GSH0039
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task InlineArray_IndexFromEndAndSpanAcrossBarrier_ReportsGsh0003AndGsh0039(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 304, 22, 304, 24)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IndexExpression"));
        Assert.Equal(
            [(Analyzer, 305, 31, 305, 32)],
            diagnostics.Ranges(GSharpDiagnostics.CrossBarrierRefStructProhibited.Id, "'r'"));
    }

    // a local of an aliased tuple type is built from a tuple literal: GSH0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task UsingAlias_TupleType_ReportsGsh0003AtTheTuple(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 314, 34, 314, 40)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "TupleExpression"));
    }

    // an is list pattern on a kernel array parameter and on a Span: GSH0003 at each is expression
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ListPatternParameter_KernelArrayAndSpanIs_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Contains((Analyzer, 375, 17, 375, 37), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
        Assert.Contains((Analyzer, 376, 17, 376, 34), diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "IsPatternExpression"));
    }

    // an anonymous type and a with expression on it: GSH0003 at the creation and at the with
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task WithExpression_AnonymousType_ReportsGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 322, 21, 322, 46)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "AnonymousObjectCreationExpression"));
        Assert.Equal(
            [(Analyzer, 323, 21, 323, 37)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "with expression on a reference type"));
    }

    // new of a record class and of a class with a primary constructor: GSH0001 at each new, and at the collection
    // expression of IEnumerable<int> (line 355)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task RecordClass_NewOfRecordAndPrimaryConstructorClass_ReportsGsh0001(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 331, 21, 331, 46), (Analyzer, 332, 21, 332, 47), (Analyzer, 355, 34, 355, 40)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id));
    }

    // an async device function that returns Task<int> and awaits Task.Yield(): GSH0004 at the name and GSH0109 at the call
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncDeviceFunction_TaskResult_ReportsGsh0004AndGsh0109(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 130, 39, 130, 51)],
            diagnostics.Ranges(GSharpDiagnostics.KernelReturnMustBeVoidOrBlittable.Id, "AwaitedValue"));
        Assert.Equal(
            [(Analyzer, 132, 19, 132, 31)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "Task.Yield()"));
    }

    // int[] e = [] is a zero-length array: GSH0003
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task EmptyCollectionExpression_ArrayTarget_ReportsGsh0003ZeroLengthArray(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 347, 23, 347, 25)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "zero-length array"));
    }

    // IEnumerable<int> e = [t, 2] is a class value that device code cannot represent: GSH0001 at the collection
    // expression, and no GSH0071 about an iterator value
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CollectionExpression_EnumerableTarget_ReportsGsh0001AtTheExpression(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 355, 34, 355, 40)],
            diagnostics.Ranges(GSharpDiagnostics.ObjectCreationNotSupported.Id)
                .Where(static r => r.StartLine == 355)
                .ToList());
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.IteratorValueMustBeEnumeratedInPlace.Id, "'e'"));
    }

    // (params int[] xs) => ... on a lambda: GSH0034 at the parameter
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ParamsLambda_ArrayParameter_ReportsGsh0034AtTheParameter(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 365, 22, 365, 37)],
            diagnostics.Ranges(GSharpDiagnostics.ParamsModifierNotSupported.Id));
    }
}
