using Kassyi.Curius.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

public partial class ManagedShadowedLocalTests
{
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void GridStrideLoop_ManagedLambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunManaged(ShadowCase.GridStrideLoop);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void SingleThread_ManagedLambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunManaged(ShadowCase.SingleThread);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void ForUnroll_ManagedLambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunManaged(ShadowCase.ForUnroll);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedAndLater_ManagedLambdaLocalsShadowOuterNames_PreservesOuterAndInnerValues() =>
        RunManaged(ShadowCase.NestedAndLater);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunction_ManagedShadowsAndIsShadowed_PreservesOuterAndInnerValues() =>
        RunManaged(ShadowCase.LocalFunction);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_ManagedLambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunManaged(ShadowCase.ManagedVersion);

    /// <summary>
    /// A local of a <c>Gpu.SyncGrid</c> lambda, or of a <c>Gpu.ForUnroll</c> or <c>Gpu.GridStrideLoop</c> lambda that
    /// holds a barrier, that shadows a local of the method: the method's local keeps its value.
    /// </summary>
    [Theory]
    [InlineData("SyncGridTopLevel")]
    [InlineData("SyncGridTwoLocals")]
    [InlineData("SyncGridNestedBlock")]
    [InlineData("SyncGridForVariable")]
    [InlineData("SyncGridForeachVariable")]
    [InlineData("SyncGridPatternVariable")]
    [InlineData("SyncGridOutVariable")]
    [InlineData("SyncGridDeconstruction")]
    [InlineData("SyncGridParameter")]
    [InlineData("SyncGridLaterLocal")]
    [InlineData("SyncGridLocalFunction")]
    [InlineData("SyncGridNested")]
    [InlineData("SyncGridReturn")]
    [InlineData("SyncGridOtherName")]
    [InlineData("ForUnrollBarrier")]
    [InlineData("ForUnrollBarrierTopLevel")]
    [InlineData("GridStrideLoopBarrier")]
    [InlineData("SyncGridInForUnroll")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void Barriers_ManagedLambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues(string name) =>
        RunManaged(ShadowCase.Barriers[name]);

    private static void RunManaged(ShadowCase shadowCase)
    {
        int[] result = [];

        ManagedKernelRun.Run(() => result = shadowCase.Launch());

        Assert.Equal(shadowCase.Expected, result);
    }
}
