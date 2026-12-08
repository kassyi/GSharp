#nullable enable
using System;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An array of arrays built in device code from kernel arrays reads and writes through to them on the managed and the
/// native path of the project.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
public class LocalJaggedArrayTests : SpanKernelPathTestBase
{
    [SkippableTheory]
    [MemberData(nameof(SpanWriteTestHelpers.Paths), MemberType = typeof(SpanWriteTestHelpers))]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Syntax)]
    [Scenario(TestScenario.HappyPath)]
    public void LocalJagged_KernelArraysAsRows_ReadsAndWritesThrough(bool managed)
    {
        int[] first = [1, 2, 3, 4];
        int[] second = [10, 20, 30, 40];
        var output = new int[4];

        Run(managed, () => LocalJaggedArrayKernels.LaunchLocalJaggedKernel(first, second, output, blockDimX: 4));

        Assert.Equal([112, 222, 332, 442], output);
        Assert.Equal([1010, 1020, 1030, 1040], second);
        Assert.Equal([1, 2, 3, 4], first);
    }
}
