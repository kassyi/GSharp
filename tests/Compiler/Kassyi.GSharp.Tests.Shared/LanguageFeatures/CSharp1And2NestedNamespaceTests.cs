#nullable enable
using Kassyi.GSharp.Tests.Shared.Syntax;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

/// <summary>
/// Types declared in <c>namespace A.B</c> and in <c>namespace A { namespace B { } }</c>, used by a kernel, run on the
/// managed path and the native path of the project: the expected values are computed by the same C# on the host.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class CSharp1And2NestedNamespaceTests : SpanKernelPathTestBase
{
    private const int ThreadCount = CSharp1And2Input.ThreadCount;

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedNamespace_DottedAndNestedDeclarations_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = NestedNamespaceKernels.NestedNamespace(t);
        }

        Run(managed, () => NestedNamespaceKernels.LaunchNestedNamespaceKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }

    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void NestedNamespace_AfterBarrierInDeviceFunction_MatchesHostResult(bool managed)
    {
        var output = new int[ThreadCount];
        var expected = new int[ThreadCount];
        for (int t = 0; t < ThreadCount; t++)
        {
            expected[t] = t + 5;
        }

        Run(managed, () => NestedNamespaceKernels.LaunchNestedNamespaceAfterBarrierKernel(output, blockDimX: ThreadCount));

        Assert.Equal(expected, output);
    }
}
