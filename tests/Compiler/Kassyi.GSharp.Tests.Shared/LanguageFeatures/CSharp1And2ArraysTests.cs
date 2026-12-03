#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Arrays and strings as device code uses them in C# 1 (Length, null compare, initializers, index types, local arrays, string parameters), run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2ArraysTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayLengthOnly_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayLengthOnlyKernels.ArrayLengthOnly(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayLengthOnlyKernels.LaunchArrayLengthOnlyKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayLengthOnly_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayLengthOnlyKernels.ArrayLengthOnly(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayLengthOnlyKernels.LaunchArrayLengthOnlyAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayNullCompare_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayNullCompareKernels.ArrayNullCompare(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayNullCompareKernels.LaunchArrayNullCompareKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayNullCompare_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayNullCompareKernels.ArrayNullCompare(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayNullCompareKernels.LaunchArrayNullCompareAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayInitializers_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayInitializersKernels.ArrayInitializers(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayInitializersKernels.LaunchArrayInitializersKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayInitializers_InDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayInitializersKernels.ArrayInitializers(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayInitializersKernels.LaunchArrayInitializersCallKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayIndexTypes_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayIndexTypesKernels.ArrayIndexTypes(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayIndexTypesKernels.LaunchArrayIndexTypesKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayIndexTypes_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayIndexTypesKernels.ArrayIndexTypes(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayIndexTypesKernels.LaunchArrayIndexTypesAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayParamMutate_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayParamMutateKernels.ArrayParamMutate(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayParamMutateKernels.LaunchArrayParamMutateKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayParamMutate_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayParamMutateKernels.ArrayParamMutate(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayParamMutateKernels.LaunchArrayParamMutateAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayNewLocal_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayNewLocalKernels.ArrayNewLocal(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayNewLocalKernels.LaunchArrayNewLocalKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ArrayNewLocal_InDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ArrayNewLocalKernels.ArrayNewLocal(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => ArrayNewLocalKernels.LaunchArrayNewLocalCallKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StringParamDevice_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = StringParamDeviceKernels.StringParamDevice(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => StringParamDeviceKernels.LaunchStringParamDeviceKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StringParamDevice_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = StringParamDeviceKernels.StringParamDevice(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => StringParamDeviceKernels.LaunchStringParamDeviceAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CoalesceStringArgument_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CoalesceStringArgumentKernels.CoalesceStringArgument(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => CoalesceStringArgumentKernels.LaunchCoalesceStringArgumentKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CoalesceStringArgument_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CoalesceStringArgumentKernels.CoalesceStringArgument(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => CoalesceStringArgumentKernels.LaunchCoalesceStringArgumentAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }
}
