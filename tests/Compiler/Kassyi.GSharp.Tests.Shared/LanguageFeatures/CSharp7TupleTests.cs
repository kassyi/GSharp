#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Tuples of C# 7 that device code runs as C# defines them, on the managed path and on the native path of the
/// project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp7TupleTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TupleDefault_FilledElementByElementAcrossBarrier_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 4];
        var expected = new int[ThreadCount * 4];
        for (int t = 0; t < ThreadCount; t++)
        {
            (int, int) plain = default;
            plain.Item1 = t;
            (int a, int b) named = default;
            named.a = t;
            named.b -= 1;
            (long a, int b) mixed = default;
            mixed.a = t - 16;
            mixed.b = 3;
            (int, int, int, int, int, int, int, int, int) wide = default;
            wide.Item8 = t;
            wide.Item9 = 9;
            expected[t] = plain.Item1 * 10 + plain.Item2;
            expected[t + 32] = named.a - named.b * 2;
            expected[t + 64] = (int)(mixed.a * 1000) + mixed.b;
            expected[t + 96] = wide.Item8 * 10 + wide.Item9;
        }

        Run(managed, () => CSharp7TupleKernels.LaunchTupleDefaultFillKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TupleParameter_VariablePassedReturnedAndPassedByRef_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 3];
        var expected = new int[ThreadCount * 3];
        for (int t = 0; t < ThreadCount; t++)
        {
            (int A, int B) p = default;
            p.A = t;
            p.B = -t;
            expected[t] = CSharp7TupleKernels.Weigh(p);
            var q = CSharp7TupleKernels.Make(t);
            expected[t + 32] = q.A * 10 + q.B;
            CSharp7TupleKernels.Bump(ref p);
            CSharp7TupleKernels.Bump(ref p);
            expected[t + 64] = p.A * 10 + p.B;
        }

        Run(managed, () => CSharp7TupleKernels.LaunchTupleDeviceFunctionKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TupleParameter_OutTupleWithOutVar_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            CSharp7TupleKernels.MakeOut(t, out var p);
            expected[t] = p.A;
            expected[t + 32] = p.B;
        }

        Run(managed, () => CSharp7TupleKernels.LaunchTupleOutParameterKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void TupleStructField_ElementAssignmentAcrossBarrier_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            var box = new TuplePairBox();
            box.Pair.A = t;
            box.Pair.B = 2;
            box.Pair.A += 1;
            expected[t] = box.Pair.A + box.Pair.B * 10;
        }

        Run(managed, () => CSharp7TupleKernels.LaunchTupleStructFieldKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
