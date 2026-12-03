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

    private static PackedExtra[] NewExtras() =>
        Enumerable.Range(0, 4)
            .Select(static i => new PackedExtra { A = (byte)i, P = 10 * i, I = 100 * i, V = new System.Numerics.Vector3(i, 0, 0) })
            .ToArray();

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedRefParameterKernel_StoreThroughRefToUnalignedMember_MatchesCSharp()
    {
        var expected = NewExtras();
        for (var i = 0; i < expected.Length; i++)
        {
            PackedAssignmentKernels.BumpThroughRef(ref expected[i]);
        }

        var actual = NewExtras();
        PackedAssignmentKernels.LaunchPackedRefParameterKernel(actual, blockDimX: (uint)actual.Length);

        Assert.Equal(expected.Select(static e => e.I), actual.Select(static e => e.I));
        Assert.Equal([100 * 0 + 5, 105, 205, 305], actual.Select(static e => e.I));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedAutoPropertyKernel_OrderedAssignmentToAutoProperty_MatchesCSharp()
    {
        var expected = NewExtras();
        for (var tid = 0; tid < expected.Length; tid++)
        {
            var k = tid;
            expected[k++].P = k;
        }

        var actual = NewExtras();
        PackedAssignmentKernels.LaunchPackedAutoPropertyKernel(actual, blockDimX: (uint)actual.Length);

        Assert.Equal(expected.Select(static e => e.P), actual.Select(static e => e.P));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedVectorComponentKernel_OrderedAssignmentToVectorComponent_MatchesCSharp()
    {
        var expected = NewExtras();
        for (var tid = 0; tid < expected.Length; tid++)
        {
            var k = tid;
            expected[k++].V.X = k;
        }

        var actual = NewExtras();
        PackedAssignmentKernels.LaunchPackedVectorComponentKernel(actual, blockDimX: (uint)actual.Length);

        Assert.Equal(expected.Select(static e => e.V.X), actual.Select(static e => e.V.X));
    }

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void PackedFusedSourceKernel_ArrayProxyAtAnOddOffset_SumsTheArray()
    {
        PackedSource[] data = [new PackedSource { A = 1, Items = [1, 2, 3, 4, 5] }];
        var result = new int[4];

        PackedAssignmentKernels.LaunchPackedFusedSourceKernel(data, result, blockDimX: 4);

        Assert.Equal([15, 15, 15, 15], result);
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
