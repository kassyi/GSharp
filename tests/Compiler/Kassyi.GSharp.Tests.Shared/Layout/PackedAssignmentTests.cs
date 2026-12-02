using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// An assignment whose right side writes the element that its left side names is evaluated in the C# order (the
/// location is found first, the left value is read before the right side). The expected values are what the same C#
/// computes on the host.
/// </summary>
public class PackedAssignmentTests
{
    private static PackedItem[] NewItems() =>
        Enumerable.Range(0, 4).Select(static i => new PackedItem { B = (byte)(i + 1), I = 10 * i }).ToArray();

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedCompoundAssignmentKernel_RightSideWritesTheElement_ReadsTheLeftValueFirst()
    {
        var expected = NewItems();
        for (var i = 0; i < expected.Length; i++)
        {
            expected[i].I += PackedAssignmentKernels.Side(expected, i);
        }

        var actual = NewItems();
        PackedAssignmentKernels.LaunchPackedCompoundAssignmentKernel(actual, blockDimX: (uint)actual.Length);

        Assert.Equal(expected.Select(static item => (item.B, item.I)), actual.Select(static item => (item.B, item.I)));
        Assert.Equal([1, 11, 21, 31], actual.Select(static item => item.I));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedSimpleAssignmentKernel_RightSideWritesTheElement_StoresTheRightValue()
    {
        var expected = NewItems();
        for (var i = 0; i < expected.Length; i++)
        {
            expected[i].I = PackedAssignmentKernels.Side(expected, i) + 4;
        }

        var actual = NewItems();
        PackedAssignmentKernels.LaunchPackedSimpleAssignmentKernel(actual, blockDimX: (uint)actual.Length);

        Assert.Equal(expected.Select(static item => (item.B, item.I)), actual.Select(static item => (item.B, item.I)));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedConstructorKernel_AssignsToItsOwnMemberByNameAndThroughThis_MatchesCSharp()
    {
        int[] input = [0, 1, 2, 3];
        var expected = input.Select(static n => new PackedSelfWriter(n).I).ToArray();
        var actual = (int[])input.Clone();

        PackedAssignmentKernels.LaunchPackedConstructorKernel(actual, blockDimX: 4);

        Assert.Equal(expected, actual);
        Assert.Equal([12, 13, 14, 15], actual);
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedDeconstructionKernel_RightSideWritesTheElement_StoresBothTargets()
    {
        var expected = NewItems();
        for (var i = 0; i < expected.Length; i++)
        {
            (expected[i].I, expected[i].B) = (PackedAssignmentKernels.Side(expected, i), (byte)2);
        }

        var actual = NewItems();
        PackedAssignmentKernels.LaunchPackedDeconstructionKernel(actual, blockDimX: (uint)actual.Length);

        Assert.Equal(expected.Select(static item => (item.B, item.I)), actual.Select(static item => (item.B, item.I)));
    }
}
