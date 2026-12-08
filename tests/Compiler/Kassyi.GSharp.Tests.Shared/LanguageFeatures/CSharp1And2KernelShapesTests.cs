#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Kernel parameters and kernel classes of C# 1 and 2 (fixed-size buffers, nullable values, arrays of structs, a
/// class split over two files), run on the managed path and the native path of the project: the expected values are
/// computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public unsafe class CSharp1And2KernelShapesTests : SpanKernelPathTestBase
{
    private const int ThreadCount = CSharp1And2Input.ThreadCount;

    private static BufferedParameter MakeBufferedParameter()
    {
        var p = new BufferedParameter { Tag = 3 };
        for (int i = 0; i < 4; i++)
        {
            p.V[i] = 10 + i;
        }

        return p;
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void FixedBufferParameter_ScalarAndArrayElement_MatchesHostResult(bool managed)
    {
        var s = MakeBufferedParameter();
        var arr = new BufferedParameter[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            arr[t].V[1] = t;
        }

        var output = new int[ThreadCount];

        Run(managed, () => KernelShapesKernels.LaunchFixedBufferParameterKernel(s, arr, output, blockDimX: ThreadCount));

        for (int t = 0; t < ThreadCount; t++)
        {
            Assert.Equal(10 + (t & 3) + 300 + t * 10000, output[t]);
            Assert.Equal(t, arr[t].V[2]);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void FixedFieldDeclarators_StructArrayElementFields_MatchesHostResult(bool managed)
    {
        var arr = new FieldPair[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            arr[t].Y = -t;
        }

        var output = new int[ThreadCount];

        Run(managed, () => KernelShapesKernels.LaunchFixedFieldDeclaratorsKernel(arr, output, blockDimX: ThreadCount));

        for (int t = 0; t < ThreadCount; t++)
        {
            Assert.Equal(t + 7 - t, output[t]);
            Assert.Equal(t, arr[t].X);
            Assert.Equal(7 - t, arr[t].Y);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NullableParameter_ArrayAndScalar_MatchesHostResult(bool managed)
    {
        var xs = new int?[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            xs[t] = t % 3 == 0 ? null : t;
        }

        int? scalar = null;
        var output = new int[ThreadCount];

        Run(managed, () => KernelShapesKernels.LaunchNullableParameterKernel(xs, scalar, output, blockDimX: ThreadCount));

        for (int t = 0; t < ThreadCount; t++)
        {
            Assert.Equal((xs[t] ?? -1) + 1000, output[t]);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void StructArrayParameter_MemberCallsOnElements_MatchesHostResult(bool managed)
    {
        var host = new AccumulatorElement[ThreadCount];
        var dev = new AccumulatorElement[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            host[t].X = t - 7;
            host[t].Y = -t;
            dev[t] = host[t];
        }

        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = KernelShapesKernels.ElementBody(host, t);
        }

        var output = new int[ThreadCount];

        Run(managed, () => KernelShapesKernels.LaunchStructArrayParameterKernel(dev, output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(host, dev);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PartialKernelClass_KernelsInTwoFiles_MatchesHostResult(bool managed)
    {
        var first = new int[ThreadCount];
        var second = new int[ThreadCount];

        Run(managed, () =>
        {
            PartialClassKernels.LaunchFirstPartKernel(first, blockDimX: ThreadCount);
            PartialClassKernels.LaunchSecondPartKernel(second, blockDimX: ThreadCount);
        });

        for (int t = 0; t < ThreadCount; t++)
        {
            Assert.Equal(t * 3 + 5 + 5, first[t]);
            Assert.Equal(t * 2 + 7 + 7, second[t]);
        }
    }
}
