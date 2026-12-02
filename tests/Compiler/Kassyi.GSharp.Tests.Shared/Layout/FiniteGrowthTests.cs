using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

public class FiniteGrowthTests
{
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.Boundary)]
    public void FiniteGrowthKernel_ConstantTypeArgument_ComputesLikeCSharp()
    {
        var expected = Enumerable.Range(0, 5).Select(static i => new Fin<int>(i).N).ToArray();
        var data = new int[5];

        FiniteGrowthKernels.LaunchFiniteGrowthKernel(data, blockDimX: 5);

        Assert.Equal(expected, data);
        Assert.Equal([0, 1, 2, 3, 4], data);
    }
}
