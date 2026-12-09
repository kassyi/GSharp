#nullable enable
using System;
using Kassyi.GSharp.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.GSharp.Tests.Cuda.Differential;

/// <summary>
/// The empty arrays that a struct holds in auto-properties keep their identity on the device: the same object compares
/// equal, two different ones do not, as in C#.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class EmptyArrayAutoPropertyTests
{
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 1, 1)]
    [InlineData(1, 0, 0)]
    public void CompareAutoProperty_EmptyArraysOfAutoProperties_DeviceComparesAsC(int x, int a, int b)
    {
        CudaCapability.EnsureGpuAvailable();
        int[][] arrays = [new int[0], new int[0]];
        var variable = arrays[x];
        var h = new EmptyAutoPropertyPair { A = arrays[a], B = arrays[b] };
        var o = new int[3];

        EmptyArrayAutoPropertyKernels.LaunchCompareAutoPropertyKernel(ref variable, h, o, blockDimX: 1);

        int[] expected = [x == a ? 1 : 0, x == b ? 1 : 0, a == b ? 1 : 0];
        Assert.True(expected.AsSpan().SequenceEqual(o),
            $"(x {x}, held {a},{b}): compared {string.Join(",", o)}, C# {string.Join(",", expected)}");
        Assert.Same(arrays[x], variable);
    }
}
