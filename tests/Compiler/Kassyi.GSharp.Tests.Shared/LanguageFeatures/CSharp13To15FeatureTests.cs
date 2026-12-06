#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Language features of C# 13 to 15 that device code runs as C# defines them, on the managed path and on the native
/// path of the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp13To15FeatureTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EscapeCharacter_CharLiteralAndConstant_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 3];
        var expected = new int[ThreadCount * 3];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = '\e' + t;
            expected[t + 32] = CSharp13To15FeatureKernels.EscapeCode(t - 20);
            expected[t + 64] = '\e' * 2 + (int)'\e';
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchEscapeCharacterKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefStructInterface_DirectCallOnTheStruct_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            int[] arr = [t, 5];
            var w = new WindowView { Data = arr };
            expected[t] = w.Length();
            expected[t + 32] = w.Length() + 1;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchRefStructInterfaceKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PartialProperty_AccessorBodiesAndFieldKeyword_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            var v = new PartialPropertyVector { Raw = t };
            v.Scaled += 3;
            v.Automatic = t - 4;
            expected[t] = v.Scaled * 100 + v.Automatic + v.Raw;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchPartialPropertyKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void OverloadResolutionPriority_HigherPriorityOverload_IsChosen(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = CSharp13To15FeatureKernels.Choose(t);
            expected[t + 32] = CSharp13To15FeatureKernels.Choose(-t);
        }

        // The overload with the priority takes a long: 2000 + t, not 1000 + t
        Assert.Equal(2000, expected[0]);

        Run(managed, () => CSharp13To15FeatureKernels.LaunchOverloadPriorityKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void MethodGroupNaturalType_VarLocalAcrossBarrier_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            var f = CSharp13To15FeatureKernels.Twice;
            expected[t] = f(t);
            expected[t + 32] = f(-t);
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchMethodGroupNaturalTypeKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void FirstClassSpan_ArrayReceiverOfSpanAndReadOnlySpanExtensions_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            int[] arr = [t, 7, -t];
            int n = arr.Bump();
            expected[t] = arr[0] * 10 + n;
            expected[t + 32] = arr.LastOf();
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchSpanReceiverKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NameofUnbound_UnboundAndBoundGenericTypes_ReturnsTheNameLength(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = nameof(NameofBox<>).Length + nameof(Dictionary<,>).Length;
            expected[t + 32] = nameof(NameofBox<int>).Length;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchNameofUnboundKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaParameterModifier_RefWithoutParameterType_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            IncrementByRef increment = (ref x) => x += 5;
            int v = t;
            increment(ref v);
            expected[t] = v;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchLambdaRefParameterKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void LambdaParameterModifier_InAndOutWithoutParameterTypes_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            ReadByIn triple = (in x) => x * 3;
            TryStep step = (x, out r) =>
            {
                r = x + 1;
                return x > 0;
            };
            int v = t - 2;
            bool ok = step(v, out int result);
            expected[t] = triple(in v) + result + (ok ? 1000 : 0);
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchLambdaInAndOutParameterKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LambdaParameterModifier_RefReadonlyWithoutParameterType_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            ReadByRefReadonly read = (ref readonly x) => x + 1;
            int v = t;
            expected[t] = read(ref v);
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchLambdaRefReadonlyParameterKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PartialConstructor_StructAcrossBarrier_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            var p = new PartialPoint(t, -t);
            expected[t] = p.X * 100 + p.Y;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchPartialConstructorKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PartialEvent_AccessorsWithoutADelegateField_StructAcrossBarrierMatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            var source = new EventSource { V = t };
            expected[t] = source.V * 2 + 1;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchPartialEventKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UnsafeIterator_PointerOperationsOutsideTheYield_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            int i = 0;
            foreach (var v in CSharp13To15FeatureKernels.PointerSequence(t))
            {
                expected[t * 2 + i] = v;
                i++;
            }
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchUnsafeIteratorKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void UnionAndClosedDeclarations_KernelThatDoesNotUseThem_Runs(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = t;
        }

        Run(managed, () => CSharp13To15FeatureKernels.LaunchUnionAndClosedDeclaredKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
