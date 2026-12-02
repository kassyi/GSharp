#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Interop;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A <c>ref</c> or <c>out</c> array kernel argument means what it means in a C# call on every path: the elements the
/// kernel writes reach the caller's array, and the array the kernel assigns to the parameter is the one the caller's
/// variable holds afterwards (another argument, a slice of one, the same array, or <see langword="null"/>). The oracle is
/// C# itself: the expected values and identities are those a C# call of the kernel's body gives.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class RefArrayArgumentDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    // The managed path runs the kernel's C#, which a ref struct parameter cannot reach from the GPU threads
    private static DiffPathRunner[] NativePaths()
    {
        var paths = DiffPaths.Available.Where(static p => p.Path != DiffPath.Managed).ToArray();
        Skip.If(paths.Length == 0, "No native or CUDA path in this build");
        return paths;
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(33)]
    public void Fill_RefArrayNeverAssigned_WritesTheCallersArray(int length)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var data = Enumerable.Range(1, length).ToArray();
            var original = data;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchFillKernel(ref data, blockDimX: 64));
            Assert.True(ReferenceEquals(original, data), $"{path.Name}: the caller's variable changed");
            Assert.True(data.All(v => v == 7 + length),
                $"{path.Name}: expected every element {7 + length}, got [{string.Join(", ", data)}]");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Reassign_OtherArgument_CallerGetsTheOtherArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            int[] other = [5, 6, 7, 8];
            var o = new int[1];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignKernel(ref a, other, o, blockDimX: 32));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is [{string.Join(", ", a)}], not the other array");
            Assert.Equal([5, 6, 7, 8], other);
            Assert.Equal(4, o[0]);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Reassign_SameArrayAsBothArguments_CallerKeepsIt()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] x = [1, 2, 3];
            var original = x;
            var o = new int[1];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignKernel(ref x, original, o, blockDimX: 4));
            Assert.True(ReferenceEquals(original, x), $"{path.Name}: the caller's variable changed");
            Assert.Equal([1, 2, 3], x);
            Assert.Equal(3, o[0]);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignNull_RefArray_CallerGetsNull()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[]? a = [1, 2, 3];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignNullKernel(ref a, blockDimX: 4));
            Assert.True(a is null, $"{path.Name}: a is not null");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignSelf_ThroughALocal_CallerKeepsItsArrayWithTheWrites()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            var original = a;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignSelfKernel(ref a, blockDimX: 4));
            Assert.True(ReferenceEquals(original, a), $"{path.Name}: the caller's variable changed");
            Assert.Equal([2, 3, 4], a);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Pick_OutArray_CallerGetsTheSource()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] src = [4, 5];
            int[]? dst = null;
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchPickKernel(src, out var picked, blockDimX: 2);
                dst = picked;
            });
            Assert.True(ReferenceEquals(src, dst), $"{path.Name}: dst is not the source array");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void Choose_OutArrayByUniformCondition_CallerGetsTheChosenArgument(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = [1];
            int[] second = [2, 2];
            int[]? dst = null;
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchChooseKernel(first, second, useSecond, out var chosen,
                    blockDimX: 8);
                dst = chosen;
            });
            Assert.True(ReferenceEquals(useSecond != 0 ? second : first, dst),
                $"{path.Name}: dst is not the {(useSecond != 0 ? "second" : "first")} array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Slice_RefSpan_CallerGetsTheSliceOfItsArray()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var length = -1;
            var first = -1;
            var sameElement = false;
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchSliceKernel(ref s, blockDimX: 1);
                length = s.Length;
                first = s.Length > 0 ? s[0] : -1;
                sameElement = s.Length > 0 && Unsafe.AreSame(ref s[0], ref data[1]);
            });
            Assert.Equal(2, length);
            Assert.Equal(11, first);
            Assert.True(sameElement, $"{path.Name}: the span does not start at element 1 of the caller's array");
        }
    }

    // The pointer launcher takes the proxy by reference and gives it back as the kernel left it: the other argument's
    // proxy, device memory on CUDA, the caller's pinned array on the native CPU path
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public unsafe void ReassignPtr_OtherProxy_CallerGetsTheOtherProxy()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            if (path.Path == DiffPath.Cuda)
            {
                using var a = new GpuBuffer<int>(3);
                using var other = new GpuBuffer<int>(4);
                using var o = new GpuBuffer<int>(1);
                var proxy = a.ToProxy();
                var otherProxy = other.ToProxy();
                RefArrayArgumentDifferentialKernels.LaunchReassignKernelPtr(ref proxy, otherProxy, o.ToProxy(),
                    blockDimX: 4);
                var outs = new int[1];
                o.CopyToHost(outs);
                Assert.Equal(otherProxy.Data, proxy.Data);
                Assert.Equal(4, proxy.Length);
                Assert.Equal(4, outs[0]);
                continue;
            }

            int[] hostA = [1, 2, 3];
            int[] hostOther = [5, 6, 7, 8];
            var hostO = new int[1];
            fixed (int* pa = hostA, pOther = hostOther, pO = hostO)
            {
                var proxy = new GSharpArrayProxy((IntPtr)pa, hostA.Length);
                var otherProxy = new GSharpArrayProxy((IntPtr)pOther, hostOther.Length);
                RefArrayArgumentDifferentialKernels.LaunchReassignKernelPtr(ref proxy, otherProxy,
                    new GSharpArrayProxy((IntPtr)pO, 1), blockDimX: 4);
                Assert.Equal(otherProxy.Data, proxy.Data);
                Assert.Equal(4, proxy.Length);
            }

            Assert.Equal(4, hostO[0]);
        }
    }
}
