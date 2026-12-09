#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// A method called on a <c>foreach</c> or <c>using</c> variable changes the variable itself, as C# defines it (a
/// defensive copy is made only for an <c>in</c> argument, a <c>readonly</c> field and a <c>ref readonly</c> variable).
/// The expected values come from the same C# run on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class ForeachVariableTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableMutatingCall_StructArray_ChangesTheIterationVariableNotTheArray(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(ForeachVariableKernels.MutatingCallStructArray);

        Run(managed, () => ForeachVariableKernels.LaunchMutatingCallStructArrayKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // sum 13, items[0].X 1: the variable is changed, the array is not
        Assert.Equal(13001, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableMutatingCall_BarrierInBody_ChangesTheIterationVariableNotTheArray(bool managed)
    {
        var output = new int[ThreadCount];
        ForeachCounter[] items = [new ForeachCounter { X = 1 }, new ForeachCounter { X = 2 }];
        // The host cannot run a barrier: the sum of (1 + 5) and (2 + 5), and the untouched first element 1, for every
        // thread
        var expected = HostValues(static _ => 13001);

        Run(managed,
            () => ForeachVariableKernels.LaunchMutatingCallBarrierInBodyKernel(items, output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(13001, output[0]);
        // The array the loop reads is not changed
        Assert.Equal(1, items[0].X);
        Assert.Equal(2, items[1].X);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachVariableMutatingCall_Span_ChangesTheIterationVariableNotTheSpan(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(ForeachVariableKernels.MutatingCallSpan);

        Run(managed, () => ForeachVariableKernels.LaunchMutatingCallSpanKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(13001, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ForeachRefVariableMutatingCall_Span_ChangesTheElement(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(ForeachVariableKernels.MutatingCallRefSpan);

        Run(managed, () => ForeachVariableKernels.LaunchMutatingCallRefSpanKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // sum 13, items[0].X 6: the element itself is changed
        Assert.Equal(13006, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UsingVariableMutatingCall_Struct_ChangesTheVariable(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(ForeachVariableKernels.MutatingCallUsingVariable);

        Run(managed,
            () => ForeachVariableKernels.LaunchMutatingCallUsingVariableKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(5, output[0]);
    }

    private static int[] HostValues(Func<int, int> function)
    {
        var values = new int[ThreadCount];
        for (int t = 0; t < values.Length; t++)
        {
            values[t] = function(t);
        }

        return values;
    }
}
