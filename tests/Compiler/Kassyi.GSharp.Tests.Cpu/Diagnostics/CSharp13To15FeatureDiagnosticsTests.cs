using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// C# 13 to 15 forms that device code reports instead of building: each is reported once, at the construct, by the
/// analyzer in both dialects. The expected ranges are (start line, start column, end line, end column) in
/// <c>CSharp13To15Forms.cs</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class CSharp13To15FeatureDiagnosticsTests
{
    private const string TestCase = "Diagnostics/LanguageFeatures/CSharp13To15Forms.cs";

    // The implicit index (^1) of an object initializer, C# 13: GSH0003 at each initializer key
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ImplicitIndexInitializer_CSharp13IndexFromEnd_ReportsGsh0003AtEachKey(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 81, 31, 81, 35), (Analyzer, 81, 41, 81, 45)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'ImplicitElementAccess'"));
    }

    // using (lock.EnterScope()) on a static System.Threading.Lock, C# 13: the call has no device implementation, the
    // static field lives in host memory, and the using of a struct without a Dispose body is not supported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LockEnterScope_UsingOnAStaticLock_ReportsGsh0109Gsh0065AndGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 89, 20, 89, 39)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Lock.EnterScope()'"));
        Assert.Equal(
            [(Analyzer, 89, 20, 89, 26)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'CSharp13To15Forms.s_lock'"));
        Assert.Equal(
            [(Analyzer, 89, 20, 89, 39)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'using of a struct whose Dispose has no body"));
    }

    // params ReadOnlySpan<int>, C# 13: GSH0034 at the parameter, as for params int[]; params List<int> is also GSH0112
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ParamsCollection_SpanAndListParameters_ReportsGsh0034AtTheParameter(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 59, 36, 59, 67), (Analyzer, 67, 37, 67, 60)],
            diagnostics.Ranges(GSharpDiagnostics.ParamsModifierNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 67, 37, 67, 60)],
            diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id, "'List<int>'"));
    }

    // where T : allows ref struct, C# 13 (also with an interface constraint): a generic device function is not compiled
    // as written, so GSH0123 at the name
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task AllowsRefStruct_GenericDeviceFunctions_ReportsGsh0123AtTheName(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 70, 25, 70, 29)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'Pass'"));
        Assert.Equal(
            [(Analyzer, 73, 27, 73, 34)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'Measure'"));
    }

    // A partial event in a struct, C# 14: the delegate field of the implementing part has no device layout (GSH0078)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task PartialEvent_StructWithADelegateField_ReportsGsh0078AtTheLocal(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 119, 13, 119, 16)],
            diagnostics.Ranges(GSharpDiagnostics.StructLayoutNotRepresentable.Id, "'_handler'"));
    }

    // A lambda converted to an expression tree, whose arguments may be optional or named since C# 14: GSH0003 at the lambda
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ExpressionTree_LambdaWithAnOptionalArgument_ReportsGsh0003AtTheLambda(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 127, 44, 127, 63)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'lambda converted to an expression tree"));
    }

    // Non-virtual static interface members, C# 15: the call is resolved at compile time but is reported as an interface
    // call (GSH0107), and the static field lives in host memory (GSH0065)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StaticInterfaceMember_MethodAndFieldThroughTheInterface_ReportsGsh0107AndGsh0065(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 135, 20, 135, 43)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "'IStaticMembers.Twice'"));
        Assert.Equal(
            [(Analyzer, 135, 46, 135, 65)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'IStaticMembers.Bias'"));
    }
}
