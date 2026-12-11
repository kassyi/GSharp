using static Kassyi.GSharp.Tests.Shared.Syntax.SpanSortTestHelpers;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// A generic device function that does not use its type parameter, named without its class and without a call
/// (<c>Sort(F&lt;int&gt;)</c>), runs as the same function named without type arguments does.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class GenericMethodGroupTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanSortTestHelpers.Paths), MemberType = typeof(SpanSortTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Sort_UnqualifiedGenericMethodGroupNotUsingT_SortsDescending(bool managed)
    {
        int[] data = [4, 9, 1, 7, 7, 3];

        Run(managed, () => GenericMethodGroupKernels.LaunchSortUnqualifiedGenericGroupKernel(
            data, gridDimX: GridDimX, blockDimX: BlockDimX));

        Assert.Equal([9, 7, 7, 4, 3, 1], data);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanSortTestHelpers.Paths), MemberType = typeof(SpanSortTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Select_UnqualifiedGenericMethodGroupNotUsingT_AppliesTheFunction(bool managed)
    {
        int[] data = [1, 2, 3, 4];
        var results = new int[1];

        Run(managed, () => GenericMethodGroupKernels.LaunchSelectUnqualifiedGenericGroupKernel(
            data, results, gridDimX: GridDimX, blockDimX: BlockDimX));

        Assert.Equal([20], results);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanSortTestHelpers.Paths), MemberType = typeof(SpanSortTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Invoke_LocalDelegateOfGenericMethodGroupNotUsingT_AppliesTheFunction(bool managed)
    {
        int[] data = [21];
        var results = new int[1];

        Run(managed, () => GenericMethodGroupKernels.LaunchLocalDelegateGenericGroupKernel(
            data, results, gridDimX: GridDimX, blockDimX: BlockDimX));

        Assert.Equal([42], results);
    }
}
