namespace Henicos.Benchmarks.Tests;

[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ArithmeticTargetSelectionTests
{
    // The default run (`arithmetic` without a target) leaves out ntt-product, whose matrix takes about 9 minutes; every
    // other benchmark stays in it, and a named target runs on its own.
    // mutant: src/Apps/Henicos.Benchmarks/Program.cs ShouldRunArithmeticTarget `&& name != NamedOnlyArithmeticTarget`
    //   -> removed (all runs ntt-product)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("all", "ntt-product", false)]
    [InlineData("all", "gbf", true)]
    [InlineData("all", "gbi", true)]
    [InlineData("all", "wide", true)]
    [InlineData("all", "sqrt-path", true)]
    [InlineData("ntt-product", "ntt-product", true)]
    [InlineData("ntt-product", "gbf", false)]
    [InlineData("gbf", "gbf", true)]
    [InlineData("gbf", "ntt-product", false)]
    public void ShouldRunArithmeticTarget_TargetAndBenchmark_FollowsTheNamedOnlyRule(
        string target, string name, bool expected) =>
        Assert.Equal(expected, Program.ShouldRunArithmeticTarget(target, name));
}
