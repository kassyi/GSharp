using System;
using System.Collections.Generic;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Core;

/// <summary>
/// One run of a kernel of <see cref="ManagedShadowedLocalKernels"/>: how to launch it (one block of
/// <see cref="ShadowCase.Count"/> threads unless the case says otherwise), and the C# result it must give.
/// </summary>
/// <param name="Launch">Launches the kernel and returns its result array.</param>
/// <param name="Expected">The values the result array must hold.</param>
internal sealed record ShadowCase(Func<int[]> Launch, int[] Expected)
{
    /// <summary>The threads of the block, so that a grid-stride loop gives each thread one index.</summary>
    public const int Count = 4;

    // 2i from the lambda's v; result[0] also gets the method's v (1)
    public static readonly ShadowCase GridStrideLoop = new(
        static () => Run(Count, static result =>
            ManagedShadowedLocalKernels.LaunchGridStrideLoopKernel(result, Count, blockDimX: Count)),
        [1, 2, 4, 6]);

    // result[0] from the lambda's v (2), result[1] from the method's v (1)
    public static readonly ShadowCase SingleThread = new(
        static () => Run(Count, static result =>
            ManagedShadowedLocalKernels.LaunchSingleThreadKernel(result, blockDimX: Count)),
        [2, 1, 0, 0]);

    // k from the lambda's v, then the method's v (1); one thread
    public static readonly ShadowCase ForUnroll = new(
        static () => Run(Count + 1, static result =>
            ManagedShadowedLocalKernels.LaunchForUnrollKernel(result, blockDimX: 1)),
        [0, 1, 2, 3, 1]);

    // i + 10 + 100i + 1000; result[0] also gets the later local (3)
    public static readonly ShadowCase NestedAndLater = new(
        static () => Run(Count, static result =>
            ManagedShadowedLocalKernels.LaunchNestedAndLaterKernel(result, Count, blockDimX: Count)),
        [1013, 1111, 1212, 1313]);

    // 3i + 10; result[0] also gets 1 + 100
    public static readonly ShadowCase LocalFunction = new(
        static () => Run(Count, static result =>
            ManagedShadowedLocalKernels.LaunchLocalFunctionKernel(result, Count, blockDimX: Count)),
        [111, 13, 16, 19]);

    // 2i (7 for i = 0, from Gpu.SingleThread) + the method's v (3)
    public static readonly ShadowCase ManagedVersion = new(
        static () => Run(Count, static result =>
            ManagedShadowedLocalKernels.LaunchManagedVersionKernel(result, Count, blockDimX: Count)),
        [10, 5, 7, 9]);

    /// <summary>
    /// The kernels of <c>ManagedShadowedLocalKernels.SyncGrid.cu.cs</c> by name: one thread each, whose result holds
    /// the method's local after the call in element 0.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ShadowCase> Barriers = new Dictionary<string, ShadowCase>
    {
        ["SyncGridTopLevel"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridTopLevelKernel(r, blockDimX: 1), 5, 7, 0, 0),
        ["SyncGridTwoLocals"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridTwoLocalsKernel(r, blockDimX: 1), 5, 7, 8, 0),
        ["SyncGridNestedBlock"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridNestedBlockKernel(r, 1, blockDimX: 1), 5, 7, 0, 0),
        ["SyncGridForVariable"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridForVariableKernel(r, blockDimX: 1), 5, 0, 1, 0),
        ["SyncGridForeachVariable"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridForeachVariableKernel(r, [4], blockDimX: 1),
            5, 4, 0, 0),
        ["SyncGridPatternVariable"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridPatternVariableKernel(r, 6, blockDimX: 1),
            5, 6, 0, 0),
        ["SyncGridOutVariable"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridOutVariableKernel(r, 1, blockDimX: 1), 5, 1000, 0, 0),
        ["SyncGridDeconstruction"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridDeconstructionKernel(r, 3, blockDimX: 1),
            11, 3, 4, 0),
        ["SyncGridParameter"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridParameterKernel(r, 2, blockDimX: 1), 0, 7, 2, 0),
        ["SyncGridLaterLocal"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridLaterLocalKernel(r, 2, blockDimX: 1), 3, 7, 0, 0),
        ["SyncGridLocalFunction"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridLocalFunctionKernel(r, 2, blockDimX: 1), 7, 3, 4, 0),
        ["SyncGridNested"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridNestedKernel(r, 2, blockDimX: 1), 5, 7, 2, 9),
        ["SyncGridReturn"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridReturnKernel(r, 2, blockDimX: 1), 5, 9, 0, 0),
        ["SyncGridOtherName"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridOtherNameKernel(r, 2, blockDimX: 1), 5, 7, 0, 0),
        ["ForUnrollBarrier"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchForUnrollBarrierKernel(r, 2, blockDimX: 1), 5, 7, 7, 0),
        ["ForUnrollBarrierTopLevel"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchForUnrollBarrierTopLevelKernel(r, blockDimX: 1), 5, 0, 1, 0),
        ["GridStrideLoopBarrier"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchGridStrideLoopBarrierKernel(r, blockDimX: 1), 5, 10, 11, 0),
        ["SyncGridInForUnroll"] = Barrier(
            static r => ManagedShadowedLocalKernels.LaunchSyncGridInForUnrollKernel(r, 2, blockDimX: 1), 5, 7, 8, 1),
    };

    private static ShadowCase Barrier(Action<int[]> launch, params int[] expected) =>
        new(() => Run(Count, launch), expected);

    private static int[] Run(int length, Action<int[]> launch)
    {
        var result = new int[length];
        launch(result);
        return result;
    }
}

/// <summary>
/// The kernels of <see cref="ManagedShadowedLocalKernels"/> on the native target (CPU or CUDA) and, on the CPU, on the
/// managed fallback, which copies each macro lambda body into the method: both must give the values C# gives.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public partial class ManagedShadowedLocalTests : TranspilerTestBase
{
    [Fact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void GridStrideLoop_LambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunNative(ShadowCase.GridStrideLoop);

    [Fact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void SingleThread_LambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunNative(ShadowCase.SingleThread);

    [Fact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void ForUnroll_LambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunNative(ShadowCase.ForUnroll);

    [Fact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedAndLater_LambdaLocalsShadowOuterNames_PreservesOuterAndInnerValues() =>
        RunNative(ShadowCase.NestedAndLater);

    [Fact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalFunction_ShadowsAndIsShadowed_PreservesOuterAndInnerValues() =>
        RunNative(ShadowCase.LocalFunction);

    [Fact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void ManagedVersion_LambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues() =>
        RunNative(ShadowCase.ManagedVersion);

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
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void Barriers_LambdaLocalShadowsMethodLocal_PreservesOuterAndInnerValues(string name) =>
        RunNative(ShadowCase.Barriers[name]);

    private static void RunNative(ShadowCase shadowCase) => Assert.Equal(shadowCase.Expected, shadowCase.Launch());
}
