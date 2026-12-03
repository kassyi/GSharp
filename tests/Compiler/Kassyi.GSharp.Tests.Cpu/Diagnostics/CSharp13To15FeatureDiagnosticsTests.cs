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
        // [^1] needs a Length (or Count) on the type, so the test case must be valid C#
        var source = RoslynTestUtility.ReadTestCase(TestCase);
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 88, 31, 88, 35), (Analyzer, 88, 41, 88, 45)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'ImplicitElementAccess'"));
    }

    // using (lock.EnterScope()) on a static System.Threading.Lock, C# 13: the call has no device implementation, the
    // static field lives in host memory (the second range is the lock statement of the next test), and the using of a
    // struct without a Dispose body is not supported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LockEnterScope_UsingOnAStaticLock_ReportsGsh0109Gsh0065AndGsh0003(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 96, 20, 96, 39)],
            diagnostics.Ranges(GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id, "'Lock.EnterScope()'"));
        Assert.Equal(
            [(Analyzer, 96, 20, 96, 26), (Analyzer, 103, 19, 103, 25)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'CSharp13To15Forms.s_lock'"));
        Assert.Equal(
            [(Analyzer, 96, 20, 96, 39)],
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
            [(Analyzer, 57, 36, 57, 67), (Analyzer, 65, 37, 65, 60), (Analyzer, 74, 41, 74, 70), (Analyzer, 80, 41, 80, 71)],
            diagnostics.Ranges(GSharpDiagnostics.ParamsModifierNotSupported.Id));
        Assert.Equal(
            [(Analyzer, 65, 37, 65, 60)],
            diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id, "'List<int>'"));
        Assert.Equal(
            [(Analyzer, 80, 41, 80, 71)],
            diagnostics.Ranges(GSharpDiagnostics.KernelParameterHasNoDeviceRepresentation.Id, "'IEnumerable<int>'"));
    }

    // lock (l) on a System.Threading.Lock, C# 13 (lowered by C# to EnterScope): the statement itself is reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task LockStatement_OnASystemThreadingLock_ReportsGsh0047AtTheKeyword(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 103, 13, 103, 17)],
            diagnostics.Ranges(GSharpDiagnostics.LockStatementInKernelProhibited.Id));
        Assert.Equal(
            [(Analyzer, 103, 13, 103, 44)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'LockStatement'"));
    }

    // "\e" in a string: the C# 13 escape is fine in a char literal, but a string local is GSH0002 at the type
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task EscapeInString_StringLocal_ReportsGsh0002AtTheType(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 110, 13, 110, 19)],
            diagnostics.Ranges(GSharpDiagnostics.StringNotSupported.Id));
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
            [(Analyzer, 68, 25, 68, 29)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'Pass'"));
        Assert.Equal(
            [(Analyzer, 71, 27, 71, 34)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'Measure'"));
        Assert.Equal(
            [(Analyzer, 74, 27, 74, 37)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'CountFirst'"));
        Assert.Equal(
            [(Analyzer, 77, 27, 77, 33)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id, "'SumAll'"));
    }

    // A partial event in a struct, C# 14, whose implementing part keeps a delegate field: the field has no device layout (GSH0078).
    // An implementing part without a field is accepted (see the value test)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task PartialEvent_ImplementingPartWithADelegateField_ReportsGsh0078AtTheLocal(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 183, 13, 183, 16)],
            diagnostics.Ranges(GSharpDiagnostics.StructLayoutNotRepresentable.Id, "'_handler'"));
    }

    // += and -= on a partial event with accessors: the compiler reads them as delegate combination (GSH0003), although
    // the accessors are ordinary methods that could be called
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task PartialEvent_SubscribeAndUnsubscribe_ReportsGsh0003AsDelegateCombination(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 174, 13, 174, 33), (Analyzer, 175, 13, 175, 33)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'delegate combination"));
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
            [(Analyzer, 157, 44, 157, 63)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "'lambda converted to an expression tree"));
    }

    // Static members in an interface bind at compile time since C# 8; the call is reported as an interface call
    // (GSH0107) and the static field lives in host memory (GSH0065). This test pins both IDs.
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task StaticInterfaceMember_MethodAndFieldThroughTheInterface_ReportsGsh0107AndGsh0065(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        Assert.Equal(
            [(Analyzer, 165, 20, 165, 43)],
            diagnostics.Ranges(GSharpDiagnostics.UnmarkedMethodCalledFromGpuCode.Id, "'IStaticMembers.Twice'"));
        Assert.Equal(
            [(Analyzer, 165, 46, 165, 65)],
            diagnostics.Ranges(GSharpDiagnostics.StaticMemberAccessNotSupported.Id, "'IStaticMembers.Bias'"));
    }
}
