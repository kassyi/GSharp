#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Language features of C# 3 that device code runs as C# defines them, on the managed path and on the native path of
/// the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp3To6ValueTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    // An output slot that a kernel never writes must not look like an expected value
    private static int[] Sentinel(int length)
    {
        var result = new int[length];
        Array.Fill(result, int.MaxValue);
        return result;
    }

    private static int[] Slots(int count, Func<int, int, int> value)
    {
        var result = new int[ThreadCount * count];
        for (int slot = 0; slot < count; slot++)
        {
            for (int t = 0; t < ThreadCount; t++)
            {
                result[(slot * ThreadCount) + t] = value(slot, t);
            }
        }

        return result;
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitLocal_TypedInitializersAcrossBarrier_MatchesHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (_, t) => CSharp3To6ValueKernels.ImplicitLocals(t));

        Run(managed, () => CSharp3To6ValueKernels.LaunchImplicitLocalKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ImplicitArray_IntAndBestCommonType_MatchesHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (_, t) => CSharp3To6ValueKernels.ImplicitArrays(t));

        Run(managed, () => CSharp3To6ValueKernels.LaunchImplicitArrayKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ObjectInitializer_PropertySetters_RunTheComputedSetter(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (_, t) => CSharp3To6ValueKernels.SetterInitializer(t));

        // The setter of B doubles the value: A = t, B = (t + 1) * 2
        Assert.Equal(0 + (1 * 2 * 100), expected[0]);

        Run(managed, () => CSharp3To6ValueKernels.LaunchObjectInitializerSetterKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CollectionInitializer_ExtensionAddOnACopy_KeepsTheOriginalSum(bool managed)
    {
        var output = Sentinel(ThreadCount * 2);
        var expected = Slots(2, (_, t) => CSharp3To6ValueKernels.ByValueAdd(t));

        // C# adds to a copy of the struct, so Sum stays 0
        Assert.Equal(7, expected[0]);

        Run(managed, () => CSharp3To6ValueKernels.LaunchCollectionInitializerByValueKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Lambda_ExpressionStatementCapturingAndDelegates_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 6);
        var expected = Slots(6, (slot, t) => slot switch
        {
            0 => CSharp3To6ValueKernels.ExpressionLambda(t),
            1 => CSharp3To6ValueKernels.StatementLambda(t),
            2 => CSharp3To6ValueKernels.CaptureChangedLocal(t),
            3 => CSharp3To6ValueKernels.CaptureMutation(t),
            4 => CSharp3To6ValueKernels.CustomDelegate(t),
            _ => CSharp3To6ValueKernels.DelegateCallSyntax(t),
        });

        // A lambda reads the variable k after k += 100
        Assert.Equal(101 + 5, expected[(2 * ThreadCount) + 5]);

        Run(managed, () => CSharp3To6ValueKernels.LaunchLambdaKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void Lambda_CreatedBeforeABarrierAndCalledAfter_MatchesHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 3);
        var expected = Slots(3, (slot, t) => slot switch
        {
            0 => t + 101,
            1 => 2 * (t - 16),
            _ => (t - 3) * (t - 3),
        });

        Run(managed, () => CSharp3To6ValueKernels.LaunchLambdaAcrossBarrierKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ExtensionMethod_IntStructAndStructCopy_MatchHostResult(bool managed)
    {
        var output = Sentinel(ThreadCount * 4);
        var expected = Slots(4, (slot, t) => slot switch
        {
            0 => CSharp3To6ValueKernels.ExtensionOnInt(t),
            1 => CSharp3To6ValueKernels.ExtensionOnStruct(t),
            2 => CSharp3To6ValueKernels.ExtensionOnStructCopy(t),
            _ => (t * 10) - 1 + ((t + 1) * 1000) + t,
        });

        // The extension raised its own copy of A: the caller still sees A = t
        Assert.Equal((1 * 1000) + 0, expected[64]);

        Run(managed, () => CSharp3To6ValueKernels.LaunchExtensionMethodKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
