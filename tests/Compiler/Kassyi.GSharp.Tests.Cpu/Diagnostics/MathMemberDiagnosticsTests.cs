#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// The overloads and generic-math aliases of <c>BigMul</c>, <c>CopySign</c>, <c>ILogB</c>, <c>MaxMagnitude</c> and
/// <c>MinMagnitude</c> that the dialect maps are not GSH0109 (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude,
/// CopySign, ILogB and Math.Sign of float and double have no device mapping)). <c>BigMul</c> that returns
/// <c>Int128</c> or <c>UInt128</c> stays GSH0109: the device has no such type.
/// </summary>
[Category(TestCategory.Compiler)]
public class MathMemberDiagnosticsTests
{
    private const string TestCase = "Diagnostics/MathMembers.cu.cs";

    // mutant: delete one System.Math.* / float.* / double.* line of the BigMul, CopySign, ILogB, MaxMagnitude or
    // MinMagnitude block in StandardCpp.yml: its call is a GSH0109
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public async Task Gsh0109_MappedMathMembers_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        // Lines 1 to 38 hold the two kernels of the mapped members
        Assert.Empty(diagnostics
            .Where(static d => d.Id == GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id && d.StartLine < 39));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Gsh0109_BigMulReturningInt128_ReportsOneAtEachCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, dialect);

        var unmapped = diagnostics
            .Where(static d => d.Id == GSharpDiagnostics.UnmappedMethodCalledFromGpuCode.Id)
            .Select(static d => d.StartLine)
            .ToList();
        Assert.Equal([44, 45], unmapped);
    }
}
