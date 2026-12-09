namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An indexer of a struct is a call of its accessor function (<see cref="StructIndexerKernels"/>): C++ has no
/// <c>operator[]</c> on the emitted struct.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Syntax)]
public class StructIndexerTests
{
    private const int Count = 4;

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexGridKernel_SingleArgumentGetter_ReadsTheComputedElement()
    {
        var output = new int[Count];

        StructIndexerKernels.LaunchIndexGridKernel(output, blockDimX: Count);

        Assert.Equal([10, 11, 12, 13], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexPairKernel_GetAndSet_StoresThroughTheSetter()
    {
        var output = new int[Count];

        StructIndexerKernels.LaunchIndexPairKernel(output, blockDimX: Count);

        // pair[0] stays t, pair[1] becomes 7
        Assert.Equal([7, 107, 207, 307], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void IndexTwoArgumentsKernel_PositionalAndNamedArguments_PassesBothToTheirParameters()
    {
        var output = new int[2 * Count];

        StructIndexerKernels.LaunchIndexTwoArgumentsKernel(output, blockDimX: Count);

        // y * Width + x with Width = 10 + t: (x 1, y 2) and (x 3, y 2) given out of order
        Assert.Equal([21, 23, 23, 25, 25, 27, 27, 29], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexOverloadsKernel_UShortIntAndTwoArguments_CallsTheIndexerThatCSharpBinds()
    {
        var output = new int[4 * Count];

        StructIndexerKernels.LaunchIndexOverloadsKernel(output, blockDimX: Count);

        // char and ushort bind this[ushort] (1), int binds this[int] (2), two ints bind this[int, int]
        Assert.Equal([1, 1, 2, 1, 1, 1, 2, 11, 1, 1, 2, 21, 1, 1, 2, 31], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexReadonlyReceiverKernel_GetterThatChangesTheStruct_WorksOnACopy()
    {
        var output = new int[3 * Count];

        StructIndexerKernels.LaunchIndexReadonlyReceiverKernel(output, blockDimX: Count);

        // The getter of an in parameter runs on a copy: both reads see Count = t (the result is (t + 1) * 100 + 1), and the struct keeps it
        Assert.Equal([101, 101, 0, 201, 201, 1, 301, 301, 2, 401, 401, 3], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexOptionalAndNameKernel_OmittedParameterAndIndexerName_UseTheirValues()
    {
        var output = new int[3 * Count];

        StructIndexerKernels.LaunchIndexOptionalAndNameKernel(output, blockDimX: Count);

        // Base + i * step with step 10 omitted and 5 given; V + i * 2 under [IndexerName("Cell")]
        Assert.Equal([10, 5, 4, 11, 6, 5, 12, 7, 6, 13, 8, 7], output);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void IndexArgumentOrderKernel_ArgumentsThatChangeALocal_AreEvaluatedLeftToRight()
    {
        var output = new int[Count];

        StructIndexerKernels.LaunchIndexArgumentOrderKernel(output, blockDimX: Count);

        // x = t, y = t + 1: y * 100 + x
        Assert.Equal([100, 201, 302, 403], output);
    }
}
