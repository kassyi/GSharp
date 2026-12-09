namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A ref struct that holds a <c>SharedMemory&lt;T&gt;</c> and lives across a barrier cannot be kept by the CPU state
/// machine, which declares it again on every resume (#2163). It is reported as GSH0039 at its declaration, and a
/// holder that is written and read between two barriers is not.
/// </summary>
[Category(TestCategory.Compiler)]
public class SharedHolderAcrossBarrierDiagnosticsTests
{
    private const string TestCase = "Diagnostics/SharedHolderAcrossBarrier.cu.cs";

    private static string Gsh0039 => GSharpDiagnostics.CrossBarrierRefStructProhibited.Id;

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task HolderOfSharedMemory_LiveAcrossABarrier_ReportsGsh0039AtTheDeclaration()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(TestCase, "Cpu");

        // HolderLiveAcrossBarrier declares h at line 19; HolderBetweenBarriers is not reported
        Assert.Equal([(DiagnosticOrigin.Analyzer, 19, 30, 19, 31)], diagnostics.Ranges(Gsh0039));
    }
}
