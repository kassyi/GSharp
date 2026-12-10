#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// An array kernel parameter is a value as in C#: the kernel may assign it, a barrier does not undo the assignment, and
/// the caller's variable keeps its array. The native CPU path passes the incoming array of a state machine kernel by
/// reference, which is only right while the body works on the frame's copy; the oracle is the C# call of the body.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ArrayParameterAssignedAcrossBarrierDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignBeforeBarrier_ParameterAssigned_ReadsTheAssignedArrayAndCallerKeepsItsOwn()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [1, 2, 3, 4];
            int[] other = [10, 20, 30, 40];
            var o = new int[4];
            path.Run(() => ArrayParameterAssignedAcrossBarrierKernels.LaunchAssignBeforeBarrierKernel(
                data, other, o, blockDimX: 4));
            Assert.True(o.AsSpan().SequenceEqual(other), $"{path.Name}: read [{string.Join(", ", o)}], not the assigned array");
            Assert.Equal([1, 2, 3, 4], data);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignBetweenBarriers_ParameterAssignedTwice_KeepsTheLatestAssignmentOnEveryResume()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [1, 2, 3, 4];
            int[] other = [10, 20, 30, 40];
            int[] third = [5, 6, 7, 8];
            var o = new int[4];
            path.Run(() => ArrayParameterAssignedAcrossBarrierKernels.LaunchAssignBetweenBarriersKernel(
                data, other, third, o, blockDimX: 4));
            Assert.Equal([510, 620, 730, 840], o);
            Assert.Equal([1, 2, 3, 4], data);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignWithoutBarrier_ParameterAssigned_ReadsTheAssignedArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [1, 2, 3, 4];
            int[] other = [10, 20, 30, 40];
            var o = new int[4];
            path.Run(() => ArrayParameterAssignedAcrossBarrierKernels.LaunchAssignWithoutBarrierKernel(
                data, other, o, blockDimX: 4));
            Assert.Equal(other, o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReadAfterBarrier_ParameterNeverAssigned_ReadsTheArgumentOnEveryResume()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [1, 2, 3, 4];
            var o = new int[4];
            path.Run(() => ArrayParameterAssignedAcrossBarrierKernels.LaunchReadAfterBarrierKernel(
                data, o, blockDimX: 4));
            Assert.Equal(data, o);
        }
    }
}
