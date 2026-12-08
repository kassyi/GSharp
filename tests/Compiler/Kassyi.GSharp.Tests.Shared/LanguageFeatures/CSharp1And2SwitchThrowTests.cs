#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// A switch section that ends in <c>throw</c>, selected by an input or not. The launch that throws sets the error slot of
/// the device, so the class has the device to itself.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
public class CSharp1And2SwitchThrowTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SwitchThrowSection_SectionNotSelected_WritesTheDefaultSection(bool managed)
    {
        var a = new int[] { 0 };
        var output = new int[CSharp1And2Input.ThreadCount];

        Run(managed, () => SwitchThrowSectionKernels.LaunchSwitchThrowSectionKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount));

        for (int t = 0; t < output.Length; t++)
        {
            Assert.Equal(t + 1, output[t]);
        }
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.SadPath)]
    public void SwitchThrowSection_SectionSelected_ThrowsInvalidOperationException(bool managed)
    {
        var a = new int[] { 1 };
        var output = new int[CSharp1And2Input.ThreadCount];

        var thrown = Record.Exception(() =>
            Run(managed, () => SwitchThrowSectionKernels.LaunchSwitchThrowSectionKernel(output, a, blockDimX: CSharp1And2Input.ThreadCount)));

        if (thrown is SkipException)
        {
            throw thrown; // the managed case of a CUDA run is skipped by design: keep it a skip
        }

        Assert.IsType<InvalidOperationException>(thrown);
    }
}
