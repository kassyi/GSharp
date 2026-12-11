using System.Text.RegularExpressions;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

// Which functions start with the stack check (TestCases/Transpiler/Emission/RecursionStackShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    private const string RecursionFunctions = "__gsharp_fn_" + Ns + "RecursionStackShapeKernels__";
    private const string StackCheck = @"__gsharp_ensure_stack\(\d+u\);";

    // A function that calls itself, or is in a cycle with others, starts with the check
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu", "Direct")]
    [InlineData("Cuda", "Direct")]
    [InlineData("Cpu", "PingA")]
    [InlineData("Cuda", "PingB")]
    [InlineData("Cpu", "Guarded")]
    [InlineData("Cuda", "Guarded")]
    public void RecursionStackCheck_FunctionInCycle_StartsWithTheCheck(string dialect, string function)
    {
        var source = Generate("RecursionStackShapeKernels", dialect);

#pragma warning disable RS0030 // Category 5: reads the generated C++, which has no syntax tree
        Assert.Matches("^" + StackCheck + "$", FirstStatementOf(source, RecursionFunctions + function));
#pragma warning restore RS0030
    }

    // A primary constructor whose field initializer calls itself starts with the check, as an explicit constructor does
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void RecursionStackCheck_PrimaryConstructorInCycle_StartsWithTheCheck(string dialect)
    {
        var source = Generate("RecursionStackShapeKernels", dialect);

#pragma warning disable RS0030 // Category 5: reads the generated C++, which has no syntax tree
        Assert.Matches("^" + StackCheck + "$", FirstStatementOf(source, "__gsharp_ctor_" + Ns + "RecursionShapePrimary"));
#pragma warning restore RS0030
    }

    // A local function that calls itself keeps the exception of its using and disposes after the catch, in the kernel
    // (which the native build copies when it lowers the kernel)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RecursionStackCheck_LocalFunctionWithUsing_KeepsTheExceptionOnTheCpu()
    {
        var kernel = KernelSource(Generate("RecursionStackShapeKernels", "Cpu"), "ShapeKernel");

        Assert.Contains("std::current_exception()", kernel, StringComparison.Ordinal);
    }

    // A function that only calls into a cycle, or does not recurse at all, has no check
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu", "Entry")]
    [InlineData("Cuda", "Entry")]
    [InlineData("Cpu", "Plain")]
    [InlineData("Cuda", "Plain")]
    public void RecursionStackCheck_FunctionOutsideEveryCycle_HasNoCheck(string dialect, string function)
    {
        var source = Generate("RecursionStackShapeKernels", dialect);

#pragma warning disable RS0030 // Category 5: reads the generated C++, which has no syntax tree
        Assert.DoesNotMatch("^" + StackCheck + "$", FirstStatementOf(source, RecursionFunctions + function));
#pragma warning restore RS0030
    }

    // A kernel is never called by device code, so it never starts with the check
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void RecursionStackCheck_Kernel_HasNoCheckOfItsOwn(string dialect)
    {
        var kernel = KernelSource(Generate("RecursionStackShapeKernels", dialect), "ShapeKernel");

#pragma warning disable RS0030 // Category 5: reads the generated C++ of the kernel, which has no syntax tree
        Assert.DoesNotMatch(@"ShapeKernel\([^\n]*\)\s*\{\s*\n" + StackCheck, kernel);
#pragma warning restore RS0030
    }

    // The CUDA prelude defines the check with an empty body (no instruction in the release build); the CPU preludes compare
    // the stack pointer below the frame with the floor of the stack
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cuda", "__gsharp_ensure_stack(TSite) {}", "__gsharp_stack_floor")]
    [InlineData("Cpu", "__gsharp_stack_pointer()", "__gsharp_stack_exhausted(site)")]
    public void RecursionStackCheck_Prelude_DefinesTheCheckPerDialect(string dialect, string present, string other)
    {
        var source = Generate("RecursionStackShapeKernels", dialect);

        Assert.Contains(present, source, StringComparison.Ordinal);
        Assert.Equal(dialect == "Cpu", source.Contains(other, StringComparison.Ordinal));
    }

    // The statement after the opening brace of the definition of the function, or its first line when it has none
    private static string FirstStatementOf(string source, string function)
    {
#pragma warning disable RS0030 // Category 5: reads the generated C++, which has no syntax tree
        var definition = Regex.Match(
            source,
            @"^[^\n;]*\b" + Regex.Escape(function) + @"\([^\n;]*\)\s*\{\s*\n(?<first>[^\n]*)",
            RegexOptions.Multiline);
#pragma warning restore RS0030
        Assert.True(definition.Success, $"{function} is not defined in the generated source.");
        return definition.Groups["first"].Value;
    }
}
