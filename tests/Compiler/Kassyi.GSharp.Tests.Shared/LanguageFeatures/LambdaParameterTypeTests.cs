#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// A lambda parameter without a written type takes the type of the delegate parameter, so the call converts its
/// argument as C# does. The expected values come from the same C# run on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class LambdaParameterTypeTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedSpanParameter_ScopedModifier_ReadsTheSpan(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.ScopedSpan);

        Run(managed, () => LambdaParameterTypeKernels.LaunchScopedSpanKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(2, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedSpanParameter_SimpleLambda_ReadsTheSpan(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.SimpleSpan);

        Run(managed, () => LambdaParameterTypeKernels.LaunchSimpleSpanKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(2, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedReadOnlySpanParameter_SimpleLambda_ReadsTheSpan(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.SimpleReadOnlySpan);

        Run(managed, () => LambdaParameterTypeKernels.LaunchSimpleReadOnlySpanKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(2, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedRefParameter_RefModifier_WritesTheArgument(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.RefModifier);

        Run(managed, () => LambdaParameterTypeKernels.LaunchRefModifierKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(5, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedDoubleParameter_IntArgument_DividesAsDouble(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.DoubleFromInt);

        Run(managed, () => LambdaParameterTypeKernels.LaunchDoubleFromIntKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        // 7 / 2 = 3.5 as a double; an integer division would give 3
        Assert.Equal(35, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void ImplicitlyTypedLongParameter_IntArgument_MultipliesAsLong(bool managed)
    {
        var output = new long[ThreadCount];
        var expected = new long[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = (long)(int.MaxValue - t) * (int.MaxValue - t);
        }

        Run(managed, () => LambdaParameterTypeKernels.LaunchLongFromIntKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedDelegateParameter_CudaAutoSpelling_CallsTheArgument(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.DelegateArgument);

        Run(managed, () => LambdaParameterTypeKernels.LaunchDelegateArgumentKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(4, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedLargeStructParameter_PassedByValue_ReadsTheStruct(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = HostValues(LambdaParameterTypeKernels.WideStruct);

        Run(managed, () => LambdaParameterTypeKernels.LaunchWideStructKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(28, output[0]);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitlyTypedLargeStructParameter_ArgumentPassedByAddress_ReadsTheStruct(bool managed)
    {
        var output = new int[ThreadCount];
        var box = new WideBox { A = 1, B = 2, C = 3, D = 4, E = 5, F = 6, G = 7, H = 8 };

        Run(managed, () => LambdaParameterTypeKernels.LaunchWideStructInKernel(box, output, blockDimX: ThreadCount));

        Assert.Equal(36, output[0]);
        Assert.Equal(36 + 31, output[31]);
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
