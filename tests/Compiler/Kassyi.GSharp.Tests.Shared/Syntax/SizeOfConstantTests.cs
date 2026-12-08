#nullable enable
using System;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// <c>sizeof</c> of a built-in type, standing alone, gives the C# constant on the managed and the native path of the
/// project.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class SizeOfConstantTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void SizeOf_BuiltInTypeOrEnum_IsTheCSharpConstant(bool managed)
    {
        var output = new int[10];
        int[] table = [10, 20, 30];

        Run(managed, () => SizeOfConstantKernels.LaunchSizeOfKernel(output, table, blockDimX: 1));

        Assert.Equal([4, 8, 8, 4, 20, -4, 2, 1, 1, 8], output);
    }
}
