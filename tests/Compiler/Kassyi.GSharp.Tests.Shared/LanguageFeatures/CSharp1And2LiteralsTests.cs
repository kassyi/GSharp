#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Literals, constants and comments in device code, run on the managed path and the native path of the project; the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2LiteralsTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CommentsAndEscapes_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CommentsAndEscapesKernels.CommentsAndEscapes(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => CommentsAndEscapesKernels.LaunchCommentsAndEscapesKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void CommentsAndEscapes_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = CommentsAndEscapesKernels.CommentsAndEscapes(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => CommentsAndEscapesKernels.LaunchCommentsAndEscapesAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LiteralsChar_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = LiteralsCharKernels.LiteralsChar(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => LiteralsCharKernels.LaunchLiteralsCharKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LiteralsChar_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = LiteralsCharKernels.LiteralsChar(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => LiteralsCharKernels.LaunchLiteralsCharAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LiteralsFloat_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = LiteralsFloatKernels.LiteralsFloat(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => LiteralsFloatKernels.LaunchLiteralsFloatKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LiteralsFloat_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = LiteralsFloatKernels.LiteralsFloat(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => LiteralsFloatKernels.LaunchLiteralsFloatAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LiteralsInteger_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new long[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = LiteralsIntegerKernels.LiteralsInteger(t, ah);
        }
        var output = new long[CSharp1And2Input.ThreadCount];

        Run(managed, () => LiteralsIntegerKernels.LaunchLiteralsIntegerKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LiteralsInteger_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new long[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = LiteralsIntegerKernels.LiteralsInteger(t, ah);
        }
        var output = new long[CSharp1And2Input.ThreadCount];

        Run(managed, () => LiteralsIntegerKernels.LaunchLiteralsIntegerAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ConstFolding_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ConstFoldingKernels.ConstFolding(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => ConstFoldingKernels.LaunchConstFoldingKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void ConstFolding_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new double[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = ConstFoldingKernels.ConstFolding(t, ah);
        }
        var output = new double[CSharp1And2Input.ThreadCount];

        Run(managed, () => ConstFoldingKernels.LaunchConstFoldingAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SizeofDefaultTypeof_InKernelBody_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SizeofDefaultTypeofKernels.SizeofDefaultTypeof(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SizeofDefaultTypeofKernels.LaunchSizeofDefaultTypeofKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SizeofDefaultTypeof_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var a = CSharp1And2Input.Create();
        var ah = CSharp1And2Input.Create();
        var expected = new int[CSharp1And2Input.ThreadCount];
        for (int t = 0; t < expected.Length; t++)
        {
            expected[t] = SizeofDefaultTypeofKernels.SizeofDefaultTypeof(t, ah);
        }
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SizeofDefaultTypeofKernels.LaunchSizeofDefaultTypeofAfterBarrierKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        Assert.Equal(expected, output);
    }
}
