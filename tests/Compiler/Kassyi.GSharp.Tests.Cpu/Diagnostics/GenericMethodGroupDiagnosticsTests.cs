using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A generic device function named without a call and without its class (<c>Sort(F&lt;int&gt;)</c>) is read as the
/// qualified form is; a call with explicit type arguments is still not translated.
/// </summary>
[Category(TestCategory.Compiler)]
public class GenericMethodGroupDiagnosticsTests
{
    // CompareGeneric<T> uses its type parameter, so only its declaration is reported (as the qualified form is)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Sort_UnqualifiedGenericMethodGroupUsingT_ReportsOnlyGSH0123(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericMethodGroupUsingT.cu.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 8, 23, 8, 37)],
            diagnostics.Ranges(GSharpDiagnostics.GenericDeviceFunctionNotCompiled.Id));
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Sort_UnqualifiedGenericMethodGroupNotUsingT_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericMethodGroupNotUsingT.cu.cs",
            dialect);

        Assert.Empty(diagnostics);
    }

    // The name of a generic method that is called is not a method group: the call is still untranslated
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Kernel_ExplicitTypeArgumentCall_StillReportsGenericName(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionExplicitCall.cu.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 12, 16, 12, 26)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "GenericName"));
    }
}
