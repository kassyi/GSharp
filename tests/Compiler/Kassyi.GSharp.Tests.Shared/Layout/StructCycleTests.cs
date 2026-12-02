using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// Structs whose getters, constructors or conversions create each other are written as forward declarations, the
/// definitions with the bodies only declared, then the bodies. The expected values are what the same C# computes on the
/// host.
/// </summary>
public class StructCycleTests
{
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void GetterCycleKernel_TwoStructsWhoseGettersCreateEachOther_MatchesCSharp()
    {
        float[] input = [1f, 2f, 3f];
        var expected = input.Select(static x => new ProbeCart { X = x }.Polar.Cart.X).ToArray();
        var actual = (float[])input.Clone();

        StructCycleKernels.LaunchGetterCycleKernel(actual, blockDimX: 3);

        Assert.Equal(expected, actual);
        Assert.Equal([3f, 5f, 7f], actual);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void ConstructorCycleKernel_TwoStructsWhoseConstructorsCreateEachOther_MatchesCSharp()
    {
        int[] input = [0, 1, 2, 3];
        var expected = input.Select(static n => new CtorFirst(n).V).ToArray();
        var actual = (int[])input.Clone();

        StructCycleKernels.LaunchConstructorCycleKernel(actual, blockDimX: 4);

        Assert.Equal(expected, actual);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void ConversionCycleKernel_TwoStructsWhoseConversionsCreateEachOther_MatchesCSharp()
    {
        int[] input = [0, 5, 10];
        var expected = input.Select(static n => ((ConvFirst)(ConvSecond)new ConvFirst { V = n }).V).ToArray();
        var actual = (int[])input.Clone();

        StructCycleKernels.LaunchConversionCycleKernel(actual, blockDimX: 3);

        Assert.Equal(expected, actual);
        Assert.Equal([2, 12, 22], actual);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void InlineArrayCycleKernel_InlineArrayInsideACycleOfBodies_MatchesCSharp()
    {
        var holder = new CycleHolder();
        holder.Items[1] = holder.Make;
        var expected = holder.Items[1].V + holder.Items[0].V;
        var actual = new int[3];

        StructCycleKernels.LaunchInlineArrayCycleKernel(actual, blockDimX: 3);

        Assert.Equal([expected, expected + 1, expected + 2], actual);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void ThreeWayConstructorCycleKernel_RingOfThreeStructs_MatchesCSharp()
    {
        int[] input = [0, 1, 2, 3, 4];
        var expected = input.Select(static n => new RingA(n).V).ToArray();
        var actual = (int[])input.Clone();

        StructCycleKernels.LaunchThreeWayConstructorCycleKernel(actual, blockDimX: 5);

        Assert.Equal(expected, actual);
    }
}
