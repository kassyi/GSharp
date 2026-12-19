#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A warp collective or a barrier-waiting call written in parentheses before a postfix operator (<c>(call)!</c>,
/// <c>(call)!.A</c>, <c>(call) with { ... }</c>) gives the value of the C# on every path of the build. The expected
/// values are the C# of each kernel computed on the host, with the lane exchange of a warp shuffle written out: lane
/// <c>t</c> reads lane <c>t ^ mask</c>. The managed path builds the state machine in the default build and the
/// stack model in the <c>CuriusManagedBarrierModel=Stack</c> build.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ParenthesizedSuspendingCallDifferentialTests
{
    private const int Threads = ParenthesizedSuspendingCallKernels.Threads;

    private static int[] PerThread(Func<int, int> value) => Enumerable.Range(0, Threads).Select(value).ToArray();

    private static void RunOnEveryPath(Action<int[]> launch, int[] expected)
    {
        var paths = DiffPaths.Available;
        Skip.If(paths.Count == 0, "No path of this build runs this launch");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            var output = new int[Threads];
            path.Run(() => launch(output));
            Assert.True(
                expected.AsSpan().SequenceEqual(output),
                $"{path.Name}: read [{string.Join(", ", output)}], expected [{string.Join(", ", expected)}]");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignedKernel_NullForgivingAfterParenthesizedShuffle_ReadsTheNeighborLane() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchAssignedKernel(o, blockDimX: Threads),
            PerThread(static t => t ^ 1));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InitializerKernel_NullForgivingAfterParenthesizedShuffle_ReadsTheNeighborLane() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchInitializerKernel(o, blockDimX: Threads),
            PerThread(static t => t ^ 1));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WaitingCallKernel_NullForgivingAfterParenthesizedWaitingCall_ReturnsTheArgument() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchWaitingCallKernel(o, blockDimX: Threads),
            PerThread(static t => t * 3));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ArgumentKernel_NullForgivingShuffleAsArgument_ReadsTheNeighborLane() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchArgumentKernel(o, blockDimX: Threads),
            PerThread(static t => t ^ 1));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ConditionKernel_NullForgivingShuffleInCondition_BranchesOnTheNeighborLane() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchConditionKernel(o, blockDimX: Threads),
            PerThread(static t => (t ^ 1) % 2 == 0 ? 100 : 200));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void BinaryOperandKernel_NullForgivingBeforeSignAndOperator_AppliesTheOperatorToTheValue() =>
        // A cast of the operand would read "+ 100" and "- 1" as a unary sign: the result of the three lines is the
        // same C# as an expression on the host, with the lane exchange of the last shuffle written out
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchBinaryOperandKernel(o, blockDimX: Threads),
            PerThread(static t => ((((t ^ 2) ^ 1) + 100 - 1) * 2)));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundKernel_NullForgivingOnTheRightOfCompoundAssignment_AppliesBothOperations() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchCompoundKernel(o, blockDimX: Threads),
            PerThread(static t => 1000 - (t ^ 1) + (-1 + t)));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void MemberKernel_NullForgivingBeforeMemberAccess_ReadsTheField() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchMemberKernel(o, blockDimX: Threads),
            PerThread(static t => t + 5));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexKernel_NullForgivingShuffleAsIndex_ReadsTheElementOfTheNeighborLane()
    {
        int[] data = PerThread(static i => i * 10);
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchIndexKernel(data, o, blockDimX: Threads),
            PerThread(static t => (t ^ 1) * 10));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void RefConditionalTargetKernel_NullForgivingOnTheRight_WritesTheChosenTarget() =>
        // The conditional picks x (the output has Threads elements), so y keeps -2
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchRefConditionalTargetKernel(o, blockDimX: Threads),
            PerThread(static t => ((t ^ 1) * 10) + -2));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WithKernel_ParenthesizedWaitingCallAsReceiver_CopiesAndChangesTheField() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchWithKernel(o, blockDimX: Threads),
            PerThread(static t => ((t + 1) * 10) + 3));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WithAfterNullForgivingKernel_NullForgivingOnTheReceiver_CopiesAndChangesTheField() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchWithAfterNullForgivingKernel(o, blockDimX: Threads),
            PerThread(static t => ((t + 1) * 10) + 4));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReturnedKernel_NullForgivingInReturnOfDeviceFunction_ReadsTheNeighborLane() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchReturnedKernel(o, blockDimX: Threads),
            PerThread(static t => t ^ 1));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ExpressionBodyKernel_NullForgivingInExpressionBodyOfDeviceFunction_ReadsTheNeighborLane() =>
        RunOnEveryPath(
            o => ParenthesizedSuspendingCallKernels.LaunchExpressionBodyKernel(o, blockDimX: Threads),
            PerThread(static t => t ^ 1));
}
