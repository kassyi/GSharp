using static Kassyi.GSharp.Tests.Shared.Helpers.DiagnosticOrigin;

namespace Kassyi.GSharp.Tests.Shared.Diagnostics;

/// <summary>
/// A generic struct whose body creates a larger construction of a generic struct at every turn of a cycle of type
/// parameters (<c>Deep&lt;T&gt;</c> creating <c>Deep&lt;Wrap&lt;T&gt;&gt;</c>) makes an unbounded set of C++ types: GSH0126
/// at the creation, and the compiler no longer overflows its stack on it.
/// </summary>
[Category(TestCategory.Compiler)]
public class GenericInstantiationExpansionTests
{
    private const string Direct = "Diagnostics/GenericInstantiationExpansion.cu.cs";
    private const string ThroughNew = "Diagnostics/GenericInstantiationExpansionThroughNew.cu.cs";

    // new Deep<Wrap<T>>(n - 1) on line 19
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_PolymorphicStructRecursion_ReportsGSH0126AtTheCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Direct, dialect);

        Assert.Equal(
            [(Analyzer, 19, 18, 19, 42)],
            diagnostics.Ranges(GSharpDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // new G<W<W<U>>>(0) in the constructor of W on line 23
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_ExpansionThroughNewT_ReportsGSH0126InTheOtherStruct(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(ThroughNew, dialect);

        Assert.Equal(
            [(Analyzer, 23, 13, 23, 30)],
            diagnostics.Ranges(GSharpDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // Two kernels that use the same expansion walk the same struct; its creation is reported once
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_TwoKernelsUsingTheSameExpansion_ReportOnce()
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(Direct, "Cuda");

        Assert.Single(diagnostics.Ranges(GSharpDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // A finite device constructor next to a method that only host code runs and that recurses with a larger type
    // argument: the host method is not part of the device definition, so nothing is reported
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_FiniteDeviceConstructorWithHostOnlyRecursion_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericInstantiationFiniteWithHostRecursion.cu.cs",
            dialect);

        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // A method that only host code runs closes a cycle of type parameters through the finite constructors that the device
    // definitions emit: no emitted body expands without end
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_HostOnlyMethodClosesTheCycle_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericInstantiationHostClosedCycle.cu.cs",
            dialect);

        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.GenericInstantiationDoesNotTerminate.Id));
    }

    // The generator alone, without the analyzers, also returns
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void RunGenerator_PolymorphicStructRecursion_DoesNotCrash()
    {
        var source = RoslynTestUtility.ReadTestCase(Direct);

        var (driver, _, _) = GeneratorTestRunner.RunGenerator(source);

        // The run does not throw, and the generator still writes the kernel (the failure is in its text)
        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.NotEmpty(run.GeneratedTrees);
        Assert.Contains(
            run.GeneratedTrees,
            static tree => tree.ToString().Contains("PolyKernel", System.StringComparison.Ordinal));
    }

    // A generic device function that calls itself with a larger type argument (polymorphic recursion) ends the
    // analysis instead of overflowing its stack. The calls with explicit type arguments are not translated yet, so each
    // one is reported where it is written
    [Theory]
    [InlineData("Diagnostics/GenericDeviceFunctionPolymorphicRecursion.cu.cs", "Cpu")]
    [InlineData("Diagnostics/GenericDeviceFunctionPolymorphicRecursion.cu.cs", "Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_PolymorphicRecursionOfADeviceFunction_ReportsEachExplicitCall(string path, string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(path, dialect);

        Assert.Equal(
            [(Analyzer, 9, 70, 9, 81), (Analyzer, 15, 19, 15, 29)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "GenericName"));
    }

    // The barrier makes the call graph walks of the state machine (SuspensionAnalysis, NativeStackEligibility) read the
    // recursion too
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_PolymorphicRecursionThroughABarrier_ReportsWithoutCrashing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionPolymorphicRecursionBarrier.cu.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 12, 24, 12, 35), (Analyzer, 19, 19, 19, 29)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "GenericName"));
        Assert.Equal(
            [(Analyzer, 9, 23, 9, 28)],
            diagnostics.Ranges(GSharpDiagnostics.RecursiveDeviceFunctionBarrierProhibited.Id));
    }

    // A cycle through two definitions: Ping asks for Pong of a larger type, Pong for Ping again
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyze_MutualPolymorphicRecursion_ReportsEachExplicitCall(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionMutualPolymorphicRecursion.cu.cs",
            dialect);

        Assert.Equal(
            [(Analyzer, 9, 69, 9, 79), (Analyzer, 12, 69, 12, 76), (Analyzer, 18, 19, 18, 28)],
            diagnostics.Ranges(GSharpDiagnostics.UnsupportedSyntax.Id, "GenericName"));
    }

    // The type arguments of the containing struct grow at each call; the one definition is compiled once
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.Boundary)]
    public async Task Analyze_PolymorphicRecursionOfAGenericStructMember_ReportsNothing(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunTestCaseAsync(
            "Diagnostics/GenericDeviceFunctionPolymorphicStaticMember.cu.cs",
            dialect);

        Assert.Empty(diagnostics);
    }
}
