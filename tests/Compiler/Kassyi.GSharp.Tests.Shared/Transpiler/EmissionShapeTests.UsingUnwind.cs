namespace Kassyi.GSharp.Tests.Shared.Transpiler;

// Which guards a failed check disposes (TestCases/Transpiler/Emission/UsingUnwindShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    // The failed checks of a kernel that dispose a guard: the calls of the unwinding trap
    private static int CountUnwindingTraps(string kernel)
    {
        var count = 0;
        var from = 0;
        while ((from = kernel.IndexOf("__gsharp_trap_unwind(", from, StringComparison.Ordinal)) >= 0)
        {
            count++;
            from += "__gsharp_trap_unwind(".Length;
        }

        return count;
    }

    // The guards that the first unwinding trap of a kernel names
    private static int CountGuardsOfTheUnwindingTrap(string kernel)
    {
        var start = kernel.IndexOf("__gsharp_trap_unwind(", StringComparison.Ordinal);
        var end = kernel.IndexOf(';', start);
        var count = 0;
        var from = start;
        while ((from = kernel.IndexOf("__gsharp_using_guard_", from, StringComparison.Ordinal)) >= 0 && from < end)
        {
            count++;
            from += "__gsharp_using_guard_".Length;
        }

        return count;
    }

    // The failed switch in a using body disposes the guard of the using; the one after it does not
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void UsingUnwind_SwitchInUsingBody_NamesTheGuard()
    {
        var kernel = KernelSource(Generate("UsingUnwindShapeKernels", "Cuda"), "BodyKernel");

        Assert.Equal(1, CountUnwindingTraps(kernel));
        Assert.Contains(", __gsharp_using_guard_0)", kernel, StringComparison.Ordinal);
    }

    // The CPU dialects unwind through exceptions and never name a guard
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("BodyKernel")]
    [InlineData("SameScopeKernel")]
    [InlineData("DeeperCallKernel")]
    [InlineData("PassedKernel")]
    public void UsingUnwind_CpuDialect_NamesNoGuard(string kernelName)
    {
        var kernel = KernelSource(Generate("UsingUnwindShapeKernels", "Cpu"), kernelName);

        Assert.DoesNotContain("__gsharp_trap_unwind", kernel, StringComparison.Ordinal);
    }

    // A lambda that is only called in the using that holds it disposes that using's guard
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void UsingUnwind_LambdaCalledInItsOwnUsing_KeepsTheDefinitionGuard()
    {
        var kernel = KernelSource(Generate("UsingUnwindShapeKernels", "Cuda"), "SameScopeKernel");

        Assert.Equal(1, CountUnwindingTraps(kernel));
    }

    // A lambda that is only called, in a deeper using, keeps the guard around its definition
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UsingUnwind_LambdaCalledInDeeperUsing_KeepsTheDefinitionGuard()
    {
        var kernel = KernelSource(Generate("UsingUnwindShapeKernels", "Cuda"), "DeeperCallKernel");

        Assert.Equal(1, CountUnwindingTraps(kernel));
        Assert.Equal(1, CountGuardsOfTheUnwindingTrap(kernel));
    }

    // A lambda with a using of its own disposes it first, then the guard around its definition
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UsingUnwind_LambdaWithOwnUsingCalledInDeeperUsing_NamesItsOwnGuardThenTheDefinitionGuard()
    {
        var kernel = KernelSource(Generate("UsingUnwindShapeKernels", "Cuda"), "OwnUsingDeeperKernel");

        Assert.Equal(1, CountUnwindingTraps(kernel));
        Assert.Equal(2, CountGuardsOfTheUnwindingTrap(kernel));
    }

    // A lambda that a device function calls keeps the guards of its definition: the call happens while the argument
    // is evaluated, where they are in scope (the behavior before the lambda bodies were told apart)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("PassedKernel")]
    [InlineData("CalledAndPassedKernel")]
    public void UsingUnwind_LambdaThatTheCompilerDoesNotSeeCalled_KeepsTheDefinitionGuards(string kernelName)
    {
        var kernel = KernelSource(Generate("UsingUnwindShapeKernels", "Cuda"), kernelName);

        Assert.Equal(1, CountUnwindingTraps(kernel));
    }

    // The body of a struct member is a function of its own: the guard of the using around the kernel's read of the
    // property is not visible there, so its failed check names none
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UsingUnwind_StructMemberRead_InUsing_NamesNoGuardInTheMember()
    {
        var generated = Generate("UsingUnwindStructMemberKernels", "Cuda");

        // The prelude defines the template with a parameter; a call names an error code
        Assert.DoesNotContain("__gsharp_trap_unwind(GSharpErrorCode::", generated, StringComparison.Ordinal);
    }
}
