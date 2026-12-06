#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Assignment, increment, conditional and evaluation-order forms of C# 1 in device code, run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2ExpressionsTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrecAssignInExpr_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PrecAssignInExprKernels.PrecAssignInExpr(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PrecAssignInExprKernels.LaunchPrecAssignInExprKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrecAssignInExpr_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PrecAssignInExprKernels.PrecAssignInExpr(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PrecAssignInExprKernels.LaunchPrecAssignInExprAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrecChainAssign_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PrecChainAssignKernels.PrecChainAssign(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PrecChainAssignKernels.LaunchPrecChainAssignKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrecChainAssign_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PrecChainAssignKernels.PrecChainAssign(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PrecChainAssignKernels.LaunchPrecChainAssignAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ConditionalOperator_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ConditionalOperatorKernels.ConditionalOperator(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => ConditionalOperatorKernels.LaunchConditionalOperatorKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ConditionalOperator_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ConditionalOperatorKernels.ConditionalOperator(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => ConditionalOperatorKernels.LaunchConditionalOperatorAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrecNestedTernary_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PrecNestedTernaryKernels.PrecNestedTernary(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PrecNestedTernaryKernels.LaunchPrecNestedTernaryKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void PrecNestedTernary_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = PrecNestedTernaryKernels.PrecNestedTernary(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => PrecNestedTernaryKernels.LaunchPrecNestedTernaryAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignInt_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CompoundAssignIntKernels.CompoundAssignInt(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => CompoundAssignIntKernels.LaunchCompoundAssignIntKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignInt_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CompoundAssignIntKernels.CompoundAssignInt(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => CompoundAssignIntKernels.LaunchCompoundAssignIntAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignArrayOrder_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CompoundAssignArrayOrderKernels.CompoundAssignArrayOrder(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => CompoundAssignArrayOrderKernels.LaunchCompoundAssignArrayOrderKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(ah, a);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CompoundAssignArrayOrder_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CompoundAssignArrayOrderKernels.CompoundAssignArrayOrder(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => CompoundAssignArrayOrderKernels.LaunchCompoundAssignArrayOrderAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
        Assert.Equal(ah, a);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IncDecForms_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = IncDecFormsKernels.IncDecForms(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => IncDecFormsKernels.LaunchIncDecFormsKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IncDecForms_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = IncDecFormsKernels.IncDecForms(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => IncDecFormsKernels.LaunchIncDecFormsAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EvalOrderCalls_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EvalOrderCallsKernels.EvalOrderCalls(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => EvalOrderCallsKernels.LaunchEvalOrderCallsKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void EvalOrderCalls_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = EvalOrderCallsKernels.EvalOrderCalls(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => EvalOrderCallsKernels.LaunchEvalOrderCallsAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SideEffectFreeStatements_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SideEffectFreeStatementsKernels.SideEffectFreeStatements(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SideEffectFreeStatementsKernels.LaunchSideEffectFreeStatementsKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SideEffectFreeStatements_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SideEffectFreeStatementsKernels.SideEffectFreeStatements(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SideEffectFreeStatementsKernels.LaunchSideEffectFreeStatementsAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IsOperatorValueType_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = IsOperatorValueTypeKernels.IsOperatorValueType(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => IsOperatorValueTypeKernels.LaunchIsOperatorValueTypeKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void IsOperatorValueType_InDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = IsOperatorValueTypeKernels.IsOperatorValueType(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => IsOperatorValueTypeKernels.LaunchIsOperatorValueTypeCallKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }
}
