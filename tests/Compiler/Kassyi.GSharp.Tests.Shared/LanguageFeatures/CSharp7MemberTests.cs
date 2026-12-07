#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures;

/// <summary>
/// Declarations, literals and parameters of C# 7.0 to 7.3 that device code runs as C# defines them, on the managed
/// path and on the native path of the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp7MemberTests : SpanKernelPathTestBase
{
    private const int ThreadCount = 32;
    private const int BinaryMask = 0b_1111_0000;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void OutVariable_TypedDiscardLambdaAndStructForms_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 3];
        var expected = new int[ThreadCount * 3];
        for (int t = 0; t < ThreadCount; t++)
        {
            CSharp7MemberKernels.TryDouble(t, out int typed);
            int viaCondition = CSharp7MemberKernels.TryDouble(t - 4, out var d1) ? d1 : -1;
            int n = t - 4;
            while (CSharp7MemberKernels.TryDouble(n, out var z) && n < 100)
            {
                n = z;
            }

            bool ok = CSharp7MemberKernels.TryDouble(t - 2, out _);
            var f = (int x) => CSharp7MemberKernels.TryDouble(x, out var d) ? d : -1;
            CSharp7MemberKernels.MakePoint(t, out var p);
            expected[t] = typed + viaCondition * 100;
            expected[t + 32] = n + (ok ? 1 : 2) * 1000;
            expected[t + 64] = f(t - 3) * 100 + p.X * 10 + p.Y;
        }

        Run(managed, () => CSharp7MemberKernels.LaunchOutVariableKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.Boundary)]
    public void BinaryLiteral_EveryWidthSwitchArmAndConst_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 2];
        var expected = new int[ThreadCount * 2];
        for (int t = 0; t < ThreadCount; t++)
        {
            int a = 0b1010_1010;
            long b = 0b1_0000_0000_0000_0000_0000_0000_0000_0000L;
            uint c = 0b1000_0000_0000_0000_0000_0000_0000_0000u;
            byte d = 0b1111_0000;
            int arm = (t % 4) switch { 0b00 => 1, 0b01 => 2, 0b1_0 => 3, _ => 4 };
            expected[t] = a + (int)(b >> 20) + (int)(c >> 28) + d + t;
            expected[t + 32] = arm + (t & BinaryMask) + 1_0;
        }

        // Each switch arm is reached by some thread
        Assert.Equal(4, expected[32..64].Select(static (v, i) => v - (i & BinaryMask) - 10).Distinct().Count());

        Run(managed, () => CSharp7MemberKernels.LaunchBinaryLiteralKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ExpressionBodiedMembers_ConstructorAccessorsAndMethodOfAStruct_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            var counter = new ExpressionBodiedCounter(t);
            counter.Value += 3;
            expected[t] = counter.Value * 100 + counter.Twice();
        }

        Run(managed, () => CSharp7MemberKernels.LaunchExpressionBodiedMembersKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void BackingFieldAttribute_AutomaticPropertyOfAStruct_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            var box = new BackingFieldBox { P = t };
            box.P += 1;
            expected[t] = box.P;
        }

        Run(managed, () => CSharp7MemberKernels.LaunchBackingFieldAttributeKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefStruct_MethodPassedByRefReturnedAndHoldingASpan_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 4];
        var expected = new int[ThreadCount * 4];
        for (int t = 0; t < ThreadCount; t++)
        {
            var counter = new RefCounter { N = t };
            counter.Increment();
            expected[t] = counter.Get();
            CSharp7MemberKernels.Bump(ref counter);
            expected[t + 32] = counter.N;
            expected[t + 64] = CSharp7MemberKernels.MakeCounter(t).N;
            int[] data = [t, 1, 2];
            var window = new RefWindow { Data = data };
            expected[t + 96] = window.Sum();
        }

        Run(managed, () => CSharp7MemberKernels.LaunchRefStructKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void GenericConstraint_UnmanagedEnumAndDelegateStructs_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount * 3];
        var expected = new int[ThreadCount * 3];
        for (int t = 0; t < ThreadCount; t++)
        {
            var unmanagedInt = new UnmanagedBox<int> { V = t, Id = 2 };
            var unmanagedLong = new UnmanagedBox<long> { V = t, Id = 3 };
            var shade = new EnumHolder<Shade> { Value = (Shade)(t % 3), Id = t };
            var holder = new DelegateHolder<Func<int>> { Id = t };
            expected[t] = unmanagedInt.V * 10 + unmanagedInt.Id + (int)unmanagedLong.V + unmanagedLong.Id;
            expected[t + 32] = shade.Id + (shade.Value == Shade.Dark ? 100 : 0);
            expected[t + 64] = holder.Id;
        }

        Run(managed, () => CSharp7MemberKernels.LaunchGenericConstraintKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void OverloadResolution_ArgumentTypesAndMethodGroup_PicksTheCSharpOverload(bool managed)
    {
        var output = new int[ThreadCount * 3];
        var expected = new int[ThreadCount * 3];
        for (int t = 0; t < ThreadCount; t++)
        {
            byte b = (byte)t;
            short sh = (short)t;
            Func<int, int> f = CSharp7MemberKernels.Twice;
            expected[t] = CSharp7MemberKernels.Pick(t) + CSharp7MemberKernels.Pick(b) * 10
                + CSharp7MemberKernels.Pick(sh) * 100 + CSharp7MemberKernels.Pick(1L) * 1000
                + CSharp7MemberKernels.Pick(new OverloadPoint()) * 10000 + CSharp7MemberKernels.Pick(1.5f) * 100000;
            expected[t + 32] = f(t);
            expected[t + 64] = OverloadChooser.Pick(t);
        }

        // int, byte and short take the int overload; long, the struct and float each take their own
        Assert.Equal(432111, expected[0]);

        // The static method of the pair is chosen, with a value that differs per thread
        Assert.Equal(2000, expected[64]);
        Assert.Equal(2031, expected[95]);

        Run(managed, () => CSharp7MemberKernels.LaunchOverloadCandidatesKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrivateProtected_DeviceFunctionOfAKernelClass_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = t * 3;
        }

        Run(managed, () => CSharp7PrivateProtectedKernels.LaunchPrivateProtectedKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
