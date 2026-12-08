#nullable enable
using System;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// A ref-returning property of a struct reads and writes the location it returns, on the managed and the native path of
/// the project.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class RefReturningStructPropertyTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void RefProperty_CompoundAssignmentAndStep_WritesTheReturnedLocation(bool managed)
    {
        int[] data = [1, 2, 3, 4];
        var output = new int[4];

        Run(managed, () => RefReturningStructPropertyKernels.LaunchRefPropertyKernel(data, output, blockDimX: 4));

        // Current: ((d + 1) * 3) + 1, then + 100 through a ref local and + 1000 through a ref argument; the output is
        // Current + CurrentReadOnly
        Assert.Equal([1107, 1110, 1113, 1116], data);
        Assert.Equal([2214, 2220, 2226, 2232], output);
    }
}
