#nullable enable
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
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

    // The pointer launchers (Launch...Ptr) take the arguments in the form the device uses: the managed path refuses them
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
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignKernel(ref a, other, o, blockDimX: 1));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is [{string.Join(", ", a)}], not the other array");
            Assert.Equal([5, 6, 7, 8], other);
            Assert.Equal(4, o[0]);
        }
    }

    // An in parameter that the kernel may take by address joins the launch beside the slot of the assigned array
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ReassignBesideIn_InValueOrElementOfOther_CallerGetsTheOtherArray(bool inIsElement)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            int[] other = [5, 6, 7, 8];
            var o = new int[1];
            var k = 40;
            if (inIsElement)
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignBesideInKernel(ref a, other, in other[1],
                    o, blockDimX: 1));
            }
            else
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignBesideInKernel(ref a, other, in k, o,
                    blockDimX: 1));
            }

            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is not the other array");
            Assert.Equal(inIsElement ? 6 + 4 : 40 + 4, o[0]);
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
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignNullKernel(ref a, blockDimX: 1));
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
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignSelfKernel(ref a, blockDimX: 1));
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
                RefArrayArgumentDifferentialKernels.LaunchPickKernel(src, out var picked, blockDimX: 1);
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
                    blockDimX: 1);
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
        foreach (var path in Paths())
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
                    blockDimX: 1);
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
                    new GSharpArrayProxy((IntPtr)pO, 1), blockDimX: 1);
                Assert.Equal(otherProxy.Data, proxy.Data);
                Assert.Equal(4, proxy.Length);
            }

            Assert.Equal(4, hostO[0]);
        }
    }

    // A launch that fails gives the pointer launcher's caller nothing of what the kernel assigned before it stopped
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public unsafe void AssignThenStopPtr_LaunchFails_CallerKeepsItsProxy(int fail)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            if (path.Path == DiffPath.Cuda)
            {
                using var a = new GpuBuffer<int>(3);
                using var other = new GpuBuffer<int>(4);
                var proxy = a.ToProxy();
                var original = proxy;
                var otherProxy = other.ToProxy();
                var thrown = Record.Exception(() =>
                    RefArrayArgumentDifferentialKernels.LaunchAssignThenStopKernelPtr(ref proxy, otherProxy, fail,
                        blockDimX: 1));
                AssertAssignThenStop(path, fail, thrown, original, otherProxy, proxy);
                continue;
            }

            int[] hostA = [1, 2, 3];
            int[] hostOther = [5, 6, 7, 8];
            fixed (int* pa = hostA, pOther = hostOther)
            {
                var proxy = new GSharpArrayProxy((IntPtr)pa, hostA.Length);
                var original = proxy;
                var otherProxy = new GSharpArrayProxy((IntPtr)pOther, hostOther.Length);
                var thrown = Record.Exception(() =>
                    RefArrayArgumentDifferentialKernels.LaunchAssignThenStopKernelPtr(ref proxy, otherProxy, fail,
                        blockDimX: 1));
                AssertAssignThenStop(path, fail, thrown, original, otherProxy, proxy);
            }
        }
    }

    private static void AssertAssignThenStop(DiffPathRunner path, int fail, Exception? thrown,
        GSharpArrayProxy original, GSharpArrayProxy other, GSharpArrayProxy result)
    {
        if (fail == 0)
        {
            Assert.True(thrown is null, $"{path.Name}: the launch threw {thrown}");
            Assert.Equal(other.Data, result.Data);
            Assert.Equal(other.Length, result.Length);
            return;
        }

        Assert.True(thrown is not null, $"{path.Name}: the failed launch did not throw");
        Assert.Contains("assigned, then stopped", thrown.Message, StringComparison.Ordinal);
        Assert.Equal(original.Data, result.Data);
        Assert.Equal(original.Length, result.Length);
    }

    // The arrays that struct arguments hold are not write-back candidates yet: the native and CUDA launchers throw where
    // C# assigns the held array
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignHeld_ArrayOfAStructArgument_ThrowsNotAnArgument()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            var original = a;
            var holder = new RefArrayHolder { Items = [4, 5] };
            var thrown = Record.Exception(() =>
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignHeldKernel(ref a, holder, blockDimX: 1)));
            if (path.Path == DiffPath.Managed)
            {
                Assert.Null(thrown);
                Assert.Same(holder.Items, a);
                continue;
            }

            var error = Assert.IsType<InvalidOperationException>(thrown);
            Assert.Equal(
                "G#: kernel 'RefArrayArgumentDifferentialKernels.AssignHeldKernel' assigned to its ref/out parameter 'a' " +
                "an array that is not one of the launch's arguments; the device cannot create an array for the caller.",
                error.Message);
            Assert.Same(original, a);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void NullableMemory_NullOrSliceOfOtherArgument_CallerGetsIt(int mode)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] own = [1, 2, 3];
            int[] otherArray = [5, 6, 7, 8];
            Memory<int>? m = own;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchNullableMemoryKernel(ref m,
                otherArray.AsMemory(), mode, blockDimX: 1));
            if (mode == 0)
            {
                Assert.True(m is null, $"{path.Name}: m has a value");
                continue;
            }

            Assert.True(m is { } value && MemoryMarshal.TryGetArray<int>(value, out var segment) &&
                ReferenceEquals(segment.Array, otherArray) && segment.Offset == 1 && segment.Count == 2,
                $"{path.Name}: m is not elements 1 and 2 of the other array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SegmentSlice_RefSegment_CallerGetsTheSliceOfItsArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var s = new ArraySegment<int>(data);
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchSegmentSliceKernel(ref s, blockDimX: 1));
            Assert.True(ReferenceEquals(data, s.Array), $"{path.Name}: the segment is over another array");
            Assert.Equal(1, s.Offset);
            Assert.Equal(2, s.Count);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SegmentFromArray_ArrayArgument_CallerGetsASegmentOverIt()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [7, 8, 9];
            var s = new ArraySegment<int>([1, 2]);
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchSegmentFromArrayKernel(ref s, items, blockDimX: 1));
            Assert.True(ReferenceEquals(items, s.Array), $"{path.Name}: the segment is not over the argument");
            Assert.Equal(0, s.Offset);
            Assert.Equal(3, s.Count);
        }
    }

    // One caller variable passed for two ref parameters is one variable in C#: the second assignment is what a[0] reads
    // and what the caller's variable holds
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void AssignBoth_SameOrSeparateVariables_ReadsAsCSharp(bool sameVariable)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = [2];
            int[] second = [3];
            int[] x = [1];
            int[] y = [1];
            var observed = new int[1];
            if (sameVariable)
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignBothKernel(ref x, ref x, first, second,
                    observed, blockDimX: 1));
                Assert.True(ReferenceEquals(second, x), $"{path.Name}: x is not the second array");
                Assert.True(observed[0] == 3, $"{path.Name}: a[0] read {observed[0]}, not the second array's 3");
                continue;
            }

            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignBothKernel(ref x, ref y, first, second,
                observed, blockDimX: 1));
            Assert.True(ReferenceEquals(first, x), $"{path.Name}: x is not the first array");
            Assert.True(ReferenceEquals(second, y), $"{path.Name}: y is not the second array");
            Assert.True(observed[0] == 2, $"{path.Name}: a[0] read {observed[0]}, not the first array's 2");
        }
    }

    // A ref parameter that the kernel only reads sees the assignment made through another one the caller passed the
    // same variable for
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadAfterAssign_SameOrSeparateVariables_ReadsAsCSharp(bool sameVariable)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] source = [7];
            int[] x = [1];
            int[] y = [1];
            var output = new int[1];
            if (sameVariable)
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReadAfterAssignKernel(ref x, ref x, source,
                    output, blockDimX: 1));
                Assert.True(output[0] == 7, $"{path.Name}: a[0] read {output[0]}, not the source's 7");
                Assert.True(ReferenceEquals(source, x), $"{path.Name}: x is not the source array");
                continue;
            }

            var original = x;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReadAfterAssignKernel(ref x, ref y, source,
                output, blockDimX: 1));
            Assert.True(output[0] == 1, $"{path.Name}: a[0] read {output[0]}, not x's 1");
            Assert.True(ReferenceEquals(original, x), $"{path.Name}: x changed");
            Assert.True(ReferenceEquals(source, y), $"{path.Name}: y is not the source array");
        }
    }

    // An out parameter that refers to the variable a ref parameter refers to keeps the caller's array until the kernel
    // assigns it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void OutFromRef_SameOrSeparateVariables_CallerGetsTheSource(bool sameVariable)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] x = [4, 5];
            var original = x;
            if (sameVariable)
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchOutFromRefKernel(out x, ref x, blockDimX: 1));
                Assert.True(ReferenceEquals(original, x), $"{path.Name}: x is not the caller's array");
                continue;
            }

            int[]? destination = null;
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchOutFromRefKernel(out var d, ref x, blockDimX: 1);
                destination = d;
            });
            Assert.True(ReferenceEquals(original, destination), $"{path.Name}: destination is not the source array");
            Assert.True(ReferenceEquals(original, x), $"{path.Name}: x changed");
        }
    }

    // Two variables that hold one array are still two variables: each keeps its own assignment
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignBoth_SeparateVariablesOfOneArray_EachGetsItsOwnAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = [2];
            int[] second = [3];
            int[] x = [1];
            var y = x;
            var observed = new int[1];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignBothKernel(ref x, ref y, first, second,
                observed, blockDimX: 1));
            Assert.True(observed[0] == 2, $"{path.Name}: a[0] read {observed[0]}, not the first array's 2");
            Assert.True(ReferenceEquals(first, x), $"{path.Name}: x is not the first array");
            Assert.True(ReferenceEquals(second, y), $"{path.Name}: y is not the second array");
        }
    }

    // The launcher takes an in or ref readonly array by value (InParameterAliasing.IsInReferenceOfKernel), so the caller
    // cannot pass it the variable of the assigned ref parameter: k holds the array x held at the call
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void InBesideAssigned_ValueOfTheAssignedVariable_ReadsTheArrayOfTheCall(bool refReadOnly)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] source = [7];
            int[] x = [1];
            var o = new int[1];
            if (refReadOnly)
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchRefReadOnlyBesideAssignedKernel(ref x, x,
                    source, o, blockDimX: 1));
            }
            else
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchInBesideAssignedKernel(ref x, x, source, o,
                    blockDimX: 1));
            }

            Assert.True(o[0] == 1, $"{path.Name}: k[0] read {o[0]}, not the 1 of x at the call");
            Assert.True(ReferenceEquals(source, x), $"{path.Name}: x is not the source array");
        }
    }

    // One proxy variable for two ref parameters of different types has no C# meaning: the pointer launcher rejects it
    // before it launches, so the array the launch would write keeps its elements
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1, "a", "b")]
    [InlineData(2, "a", "c")]
    [InlineData(3, "b", "c")]
    public void AssignThreeTypesPtr_OneProxyForTwoTypes_Throws(int pair, string first, string second)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            using var arrays = new PathArrays(path);
            var shared = arrays.Of([1, 2], out var readShared);
            var other = arrays.Of([7, 8], out _);
            var third = arrays.Of([0.5f, 1f]);
            var firstArray = arrays.Of([5, 6], out _);
            var sharedBefore = shared;
            var thrown = pair switch
            {
                1 => Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignThreeTypesKernelPtr(
                    ref shared, ref shared, ref third, firstArray, firstArray, third, shared, blockDimX: 1)),
                2 => Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignThreeTypesKernelPtr(
                    ref shared, ref other, ref shared, firstArray, firstArray, third, shared, blockDimX: 1)),
                _ => Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignThreeTypesKernelPtr(
                    ref other, ref shared, ref shared, firstArray, firstArray, third, shared, blockDimX: 1))
            };
            var error = Assert.IsType<ArgumentException>(thrown);
            Assert.Equal(
                $"G#: kernel 'RefArrayArgumentDifferentialKernels.AssignThreeTypesKernel' got one proxy variable for " +
                $"its ref/out parameters '{first}' and '{second}', whose types differ; C# cannot pass one variable " +
                $"for both. Pass a separate proxy for each. (Parameter '{second}')",
                error.Message);
            Assert.True(readShared() is [1, 2], $"{path.Name}: the launch wrote [{string.Join(", ", readShared())}]");
            Assert.Equal(sharedBefore.Data, shared.Data);
            Assert.Equal(sharedBefore.Length, shared.Length);
        }
    }

    // Separate proxies for the three parameters launch, and each gets the array the kernel assigned
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignThreeTypesPtr_SeparateProxies_LaunchesAndAssigns()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            using var arrays = new PathArrays(path);
            var a = arrays.Of([1], out _);
            var b = arrays.Of([2], out _);
            var c = arrays.Of([0.5f]);
            var firstArray = arrays.Of([5], out _);
            var secondArray = arrays.Of([6], out _);
            var third = arrays.Of([2.5f]);
            var observed = arrays.Of([0], out var readObserved);
            var thrown = Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignThreeTypesKernelPtr(
                ref a, ref b, ref c, firstArray, secondArray, third, observed, blockDimX: 1));
            Assert.True(thrown is null, $"{path.Name}: the launch threw {thrown}");
            Assert.True(readObserved() is [5], $"{path.Name}: observed is [{string.Join(", ", readObserved())}]");
            Assert.Equal(firstArray.Data, a.Data);
            Assert.Equal(secondArray.Data, b.Data);
            Assert.Equal(third.Data, c.Data);
        }
    }

    // An out array beside a ReadOnlySpan, and two Nullable memories of different element types: each pair of one proxy
    // type is rejected when the caller passes one proxy variable for it
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, "a", "b")]
    [InlineData(true, "c", "d")]
    public void AssignMixedKindsPtr_OneProxyForTwoTypes_Throws(bool nullablePair, string first, string second)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            using var arrays = new PathArrays(path);
            var proxy = arrays.Of([1, 2], out var readProxy);
            var other = arrays.Of([3, 4], out _);
            var floats = arrays.Of([0.5f, 1f]);
            GSharpArrayProxy? nullable = proxy;
            GSharpArrayProxy? otherNullable = other;
            var proxyBefore = proxy;
            var otherBefore = other;
            var nullableBefore = nullable;
            var otherNullableBefore = otherNullable;
            var thrown = nullablePair
                ? Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignMixedKindsKernelPtr(ref proxy,
                    ref other, ref nullable, ref nullable, proxy, proxy, floats, blockDimX: 1))
                : Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignMixedKindsKernelPtr(ref proxy,
                    ref proxy, ref nullable, ref otherNullable, proxy, proxy, floats, blockDimX: 1));
            var error = Assert.IsType<ArgumentException>(thrown);
            Assert.Equal(
                $"G#: kernel 'RefArrayArgumentDifferentialKernels.AssignMixedKindsKernel' got one proxy variable for " +
                $"its ref/out parameters '{first}' and '{second}', whose types differ; C# cannot pass one variable " +
                $"for both. Pass a separate proxy for each. (Parameter '{second}')",
                error.Message);
            Assert.True(readProxy() is [1, 2], $"{path.Name}: the launch wrote [{string.Join(", ", readProxy())}]");
            Assert.True(SameProxy(proxy, proxyBefore) && SameProxy(other, otherBefore) &&
                SameProxy(nullable, nullableBefore) && SameProxy(otherNullable, otherNullableBefore),
                $"{path.Name}: a proxy changed");
        }
    }

    // Four separate proxies launch, and each of the out array, the ReadOnlySpan and the two Nullable memories gets the
    // array the kernel assigned
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignMixedKindsPtr_SeparateProxies_LaunchesAndAssigns()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            using var arrays = new PathArrays(path);
            var a = arrays.Of([1], out _);
            var b = arrays.Of([2], out _);
            GSharpArrayProxy? c = arrays.Of([3], out _);
            GSharpArrayProxy? d = arrays.Of([0.5f]);
            var firstArray = arrays.Of([5], out _);
            var secondArray = arrays.Of([6], out _);
            var third = arrays.Of([2.5f]);
            var thrown = Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignMixedKindsKernelPtr(
                ref a, ref b, ref c, ref d, firstArray, secondArray, third, blockDimX: 1));
            Assert.True(thrown is null, $"{path.Name}: the launch threw {thrown}");
            Assert.Equal(firstArray.Data, a.Data);
            Assert.Equal(secondArray.Data, b.Data);
            Assert.True(c is { } cValue && cValue.Data == firstArray.Data && cValue.Length == firstArray.Length,
                $"{path.Name}: c is not the first array");
            Assert.True(d is { } dValue && dValue.Data == third.Data && dValue.Length == third.Length,
                $"{path.Name}: d is not the third array");
        }
    }

    // Two variables that hold equal proxies are two variables: the pointer launcher launches, as C# would for two
    // variables that hold one array
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignThreeTypesPtr_TwoVariablesOfEqualProxies_Launches()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            using var arrays = new PathArrays(path);
            var a = arrays.Of([1], out _);
            var b = a;
            var c = arrays.Of([0.5f]);
            var firstArray = arrays.Of([5], out _);
            var secondArray = arrays.Of([6], out _);
            var third = arrays.Of([2.5f]);
            var observed = arrays.Of([0], out var readObserved);
            var thrown = Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignThreeTypesKernelPtr(
                ref a, ref b, ref c, firstArray, secondArray, third, observed, blockDimX: 1));
            Assert.True(thrown is null, $"{path.Name}: the launch threw {thrown}");
            Assert.True(readObserved() is [5], $"{path.Name}: observed is [{string.Join(", ", readObserved())}]");
            Assert.Equal(firstArray.Data, a.Data);
            Assert.Equal(secondArray.Data, b.Data);
        }
    }

    // Element types that share their short name are two types: the pointer launcher rejects one proxy for both, and the
    // launcher with arrays assigns each its own array
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignTwoItemsPtr_OneProxyForTwoElementTypesOfOneShortName_Throws()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            using var arrays = new PathArrays(path);
            var proxy = arrays.Of([1, 2], out _);
            var thrown = Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchAssignTwoItemsKernelPtr(
                ref proxy, ref proxy, proxy, proxy, blockDimX: 1));
            var error = Assert.IsType<ArgumentException>(thrown);
            Assert.Contains("'a' and 'b', whose types differ", error.Message, StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignTwoItems_ElementTypesOfOneShortName_EachGetsItsArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            FirstScope.Item[] a = [new() { Value = 1 }];
            SecondScope.Item[] b = [new() { Value = 2 }];
            FirstScope.Item[] first = [new() { Value = 3 }];
            SecondScope.Item[] second = [new() { Value = 4 }];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchAssignTwoItemsKernel(ref a, ref b, first, second,
                blockDimX: 1));
            Assert.True(ReferenceEquals(first, a), $"{path.Name}: a is not the first array");
            Assert.True(ReferenceEquals(second, b), $"{path.Name}: b is not the second array");
        }
    }

    private static bool SameProxy(GSharpArrayProxy x, GSharpArrayProxy y) => x.Data == y.Data && x.Length == y.Length;

    private static bool SameProxy(GSharpArrayProxy? x, GSharpArrayProxy? y) =>
        x is { } xValue ? y is { } yValue && SameProxy(xValue, yValue) : y is null;

    // The arrays of a pointer launch on one path: pinned host arrays on the native path, device buffers on CUDA
    private sealed class PathArrays(DiffPathRunner path) : IDisposable
    {
        private readonly bool _isCuda = path.Path == DiffPath.Cuda;
        private readonly System.Collections.Generic.List<GCHandle> _handles = [];
        private readonly System.Collections.Generic.List<IDisposable> _buffers = [];

        public GSharpArrayProxy Of(int[] values, out Func<int[]> read)
        {
            if (_isCuda)
            {
                var buffer = new GpuBuffer<int>(values.Length);
                _buffers.Add(buffer);
                buffer.CopyToDevice(values);
                read = () =>
                {
                    var copy = new int[values.Length];
                    buffer.CopyToHost(copy);
                    return copy;
                };
                return buffer.ToProxy();
            }

            var handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            _handles.Add(handle);
            read = () => values;
            return new GSharpArrayProxy(handle.AddrOfPinnedObject(), values.Length);
        }

        public GSharpArrayProxy Of(float[] values)
        {
            if (_isCuda)
            {
                var buffer = new GpuBuffer<float>(values.Length);
                _buffers.Add(buffer);
                buffer.CopyToDevice(values);
                return buffer.ToProxy();
            }

            var handle = GCHandle.Alloc(values, GCHandleType.Pinned);
            _handles.Add(handle);
            return new GSharpArrayProxy(handle.AddrOfPinnedObject(), values.Length);
        }

        public void Dispose()
        {
            foreach (var buffer in _buffers)
            {
                buffer.Dispose();
            }

            foreach (var handle in _handles)
            {
                handle.Free();
            }
        }
    }

    // Two ref spans the caller passed one variable for: the second slice starts from the first
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoSpans_SameOrSeparateVariables_SliceAsCSharp(bool sameVariable)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var o = new int[1];
            var sStart = -1;
            var tStart = -1;
            path.Run(() =>
            {
                Span<int> s = data;
                Span<int> t = data;
                if (sameVariable)
                {
                    RefArrayArgumentDifferentialKernels.LaunchTwoSpansKernel(ref s, ref s, o, blockDimX: 1);
                    t = s;
                }
                else
                {
                    RefArrayArgumentDifferentialKernels.LaunchTwoSpansKernel(ref s, ref t, o, blockDimX: 1);
                }

                sStart = s.Length > 0 ? s[0] : -1;
                tStart = t.Length > 0 ? t[0] : -1;
            });
            Assert.True(o[0] == (sameVariable ? 12 : 11), $"{path.Name}: s[0] read {o[0]}");
            Assert.True(sStart == (sameVariable ? 12 : 11) && tStart == (sameVariable ? 12 : 11),
                $"{path.Name}: s starts at {sStart}, t at {tStart}");
        }
    }

    // Only thread 0 assigns the span, so there is no race; the other threads never touch it
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(2)]
    [InlineData(4)]
    public void OneThreadSlice_ThreadZeroOfFour_CallerGetsTheSlice(int start)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var length = -1;
            var sameElement = true;
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchOneThreadSliceKernel(ref s, start, blockDimX: 4);
                length = s.Length;
                sameElement = s.Length == 0 || Unsafe.AreSame(ref s[0], ref data[start]);
            });
            Assert.True(length == 4 - start, $"{path.Name}: the span has length {length}");
            Assert.True(sameElement, $"{path.Name}: the span does not start at element {start} of the caller's array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReadOnlySlice_RefReadOnlySpan_CallerGetsTheSlice()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var length = -1;
            var sameElement = false;
            path.Run(() =>
            {
                ReadOnlySpan<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchReadOnlySliceKernel(ref s, blockDimX: 1);
                length = s.Length;
                sameElement = s.Length > 0 &&
                    Unsafe.AreSame(ref Unsafe.AsRef(in MemoryMarshal.GetReference(s)), ref data[1]);
            });
            Assert.True(length == 2, $"{path.Name}: the span has length {length}");
            Assert.True(sameElement, $"{path.Name}: the span does not start at element 1 of the caller's array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OutSlice_OutSpan_CallerGetsTheSliceOfTheArgument()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] src = [20, 21, 22, 23];
            var length = -1;
            var sameElement = false;
            path.Run(() =>
            {
                Span<int> s;
                RefArrayArgumentDifferentialKernels.LaunchOutSliceKernel(src, out s, blockDimX: 1);
                length = s.Length;
                sameElement = s.Length > 0 && Unsafe.AreSame(ref s[0], ref src[1]);
            });
            Assert.True(length == 2, $"{path.Name}: the span has length {length}");
            Assert.True(sameElement, $"{path.Name}: the span does not start at element 1 of the argument");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignDefault_RefSpan_CallerGetsDefault()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var isDefault = false;
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchAssignDefaultKernel(ref s, blockDimX: 1);
                isDefault = s == default;
            });
            Assert.True(isDefault, $"{path.Name}: the span is not default");
        }
    }

    // The barrier orders thread 0's assignment before the reads of the other threads, so every thread reads the new
    // length (the managed stack model and the state machine give one value)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void BarrierRead_SliceBeforeTheBarrier_EveryThreadReadsTheSlice()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13, 14, 15, 16, 17];
            var o = new int[4];
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchBarrierReadKernel(ref s, o, blockDimX: 4);
            });
            Assert.True(o is [7, 7, 7, 7], $"{path.Name}: the threads read [{string.Join(", ", o)}]");
        }
    }

    // The kernel never assigns the span: the caller keeps its own span and sees the writes of every thread
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void RefSpanWrite_NeverAssigned_CallerKeepsItsSpan()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [1, 2, 3, 4];
            var length = -1;
            var sameElement = false;
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchRefSpanWriteKernel(ref s, blockDimX: 4);
                length = s.Length;
                sameElement = s.Length > 0 && Unsafe.AreSame(ref s[0], ref data[0]);
            });
            Assert.True(length == 4 && sameElement, $"{path.Name}: the caller's span changed");
            Assert.True(data is [11, 11, 11, 11], $"{path.Name}: data is [{string.Join(", ", data)}]");
        }
    }

    // An in span is the launcher's value parameter on every path
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void InAdd_InSpan_WritesTheCallersElements()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var data = new int[4];
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchInAddKernel(s, blockDimX: 4);
            });
            Assert.True(data is [10, 10, 10, 10], $"{path.Name}: data is [{string.Join(", ", data)}]");
        }
    }

    // The store past the end is not reached: the kernel assigns the span and returns
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThenFail_NoFailure_CallerGetsTheSlice()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var o = new int[1];
            var length = -1;
            var sameElement = false;
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayArgumentDifferentialKernels.LaunchAssignThenFailKernel(ref s, o, at: 0, blockDimX: 1);
                length = s.Length;
                sameElement = s.Length > 0 && Unsafe.AreSame(ref s[0], ref data[1]);
            });
            Assert.True(length == 2 && sameElement, $"{path.Name}: the span has length {length}");
            Assert.Equal(1, o[0]);
        }
    }

    // The managed path alone: the kernel reaches the out-of-range store after it assigned the span, and C# leaves the
    // assignment in the caller's variable. The native and CUDA launchers keep the caller's span of a failed launch (a
    // divergence of its own), and a release CUDA build does not check the index
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignThenFail_RefSpanStoreOutOfRange_CallerGetsTheSliceAndTheFailureComesOut()
    {
        var paths = Paths().Where(static p => p.Path == DiffPath.Managed).ToArray();
        Skip.If(paths.Length == 0, "No managed path in this build");
        foreach (var path in paths)
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var o = new int[1];
            Exception? thrown = null;
            var length = -1;
            var sameElement = false;
            path.Run(() =>
            {
                Span<int> s = data;
                try
                {
                    RefArrayArgumentDifferentialKernels.LaunchAssignThenFailKernel(ref s, o, at: 1, blockDimX: 1);
                }
                catch (Exception ex)
                {
                    thrown = ex;
                }

                length = s.Length;
                sameElement = s.Length > 0 && Unsafe.AreSame(ref s[0], ref data[1]);
            });
            Assert.True(thrown is not null, $"{path.Name}: the launch did not throw");
            Assert.True(length == 2 && sameElement, $"{path.Name}: the span has length {length}");
        }
    }

    // Separate variables for three parameters of different types: the non-pointer launcher assigns each
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignThreeTypes_SeparateVariables_AssignsEach()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = [5];
            int[] second = [6, 7];
            float[] third = [2.5f];
            var observed = new int[1];
            int[] a = [1];
            float[] c = [0.5f];
            var sameSecond = false;
            var bLength = -1;
            path.Run(() =>
            {
                Span<int> b = [2];
                RefArrayArgumentDifferentialKernels.LaunchAssignThreeTypesKernel(ref a, ref b, ref c, first, second,
                    third, observed, blockDimX: 1);
                bLength = b.Length;
                sameSecond = b.Length > 0 && Unsafe.AreSame(ref b[0], ref second[0]);
            });
            Assert.True(ReferenceEquals(a, first), $"{path.Name}: a is not the first array");
            Assert.True(bLength == 2 && sameSecond, $"{path.Name}: b is not the second array");
            Assert.True(ReferenceEquals(c, third), $"{path.Name}: c is not the third array");
            Assert.True(observed is [5], $"{path.Name}: observed is [{string.Join(", ", observed)}]");
        }
    }

    // An out array, a ReadOnlySpan and two Nullable memories, each assigned by the non-pointer launcher
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignMixedKinds_SeparateVariables_AssignsEach()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = [5];
            int[] second = [6, 7];
            float[] third = [2.5f];
            int[]? a = null;
            Memory<int>? c = null;
            Memory<float>? d = null;
            var sameSecond = false;
            var bLength = -1;
            path.Run(() =>
            {
                ReadOnlySpan<int> b = [2];
                RefArrayArgumentDifferentialKernels.LaunchAssignMixedKindsKernel(out a, ref b, ref c, ref d, first,
                    second, third, blockDimX: 1);
                bLength = b.Length;
                sameSecond = b.Length > 0 &&
                    Unsafe.AreSame(ref Unsafe.AsRef(in MemoryMarshal.GetReference(b)), ref second[0]);
            });
            Assert.True(ReferenceEquals(a, first), $"{path.Name}: a is not the first array");
            Assert.True(bLength == 2 && sameSecond, $"{path.Name}: b is not the second array");
            Assert.True(c is { } cValue && cValue.Span.Length == 1 && cValue.Span[0] == 5,
                $"{path.Name}: c is not the first array");
            Assert.True(d is { } dValue && dValue.Span.Length == 1 && dValue.Span[0] == 2.5f,
                $"{path.Name}: d is not the third array");
        }
    }

    // The out parameter that shares the ref one's slot has the caller's elements on the device
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OutFromRefIncrement_SameVariable_IncrementsTheCallersElement()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] x = [4, 5];
            var original = x;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchOutFromRefIncrementKernel(out x, ref x,
                blockDimX: 1));
            Assert.True(ReferenceEquals(original, x), $"{path.Name}: x is not the caller's array");
            Assert.True(x is [5, 5], $"{path.Name}: x is [{string.Join(", ", x)}], not [5, 5]");
        }
    }

    // Reading the ref parameter after assigning the out one sees the assignment only through a shared slot
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void OutThenRead_SameOrSeparateVariables_ReadsAsCSharp(bool sameVariable)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] x = [1];
            int[] other = [8];
            var o = new int[1];
            if (sameVariable)
            {
                path.Run(() => RefArrayArgumentDifferentialKernels.LaunchOutThenReadKernel(out x, ref x, other, o,
                    blockDimX: 1));
                Assert.True(o[0] == 8, $"{path.Name}: source[0] read {o[0]}, not other's 8");
                Assert.True(ReferenceEquals(other, x), $"{path.Name}: x is not the other array");
                continue;
            }

            var original = x;
            int[]? destination = null;
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchOutThenReadKernel(out var d, ref x, other, o, blockDimX: 1);
                destination = d;
            });
            Assert.True(o[0] == 1, $"{path.Name}: source[0] read {o[0]}, not x's 1");
            Assert.True(ReferenceEquals(other, destination), $"{path.Name}: destination is not the other array");
            Assert.True(ReferenceEquals(original, x), $"{path.Name}: x changed");
        }
    }

    // A ref array and another argument holding the same array are one array: neither copy-back undoes the other's write
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteThroughRef_SameArrayAsAnotherArgument_KeepsBothWrites()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [1, 2, 3];
            var a = data;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchWriteThroughRefKernel(ref a, data, blockDimX: 1));
            Assert.True(data is [5, 6, 3], $"{path.Name}: data is [{string.Join(", ", data)}], not [5, 6, 3]");
            Assert.True(ReferenceEquals(data, a), $"{path.Name}: a changed");
        }
    }

    // The assigned ref array holds the array that the in parameter's element and the output belong to: the write through
    // the output stays after the launch
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReassignBesideIn_RefArrayIsTheOutputArray_KeepsTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] shared = [40, 41];
            int[] other = [5, 6, 7, 8];
            var a = shared;
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignBesideInKernel(ref a, other, in shared[0],
                shared, blockDimX: 1));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is not the other array");
            Assert.True(shared is [44, 41], $"{path.Name}: shared is [{string.Join(", ", shared)}], not [44, 41]");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SuppressedAssign_NullForgivingTarget_CallerGetsTheOtherArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[]? a = [1, 2, 3];
            int[] other = [5, 6];
            var o = new int[1];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchSuppressedAssignKernel(ref a, other, o,
                blockDimX: 1));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is not the other array");
            Assert.True(o[0] == 1, $"{path.Name}: o[0] is {o[0]}");
        }
    }

    // The launcher reads the slot back by synchronizing, which a stream being captured into a graph cannot do; it
    // rejects the launch before it allocates or enqueues anything
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignPtr_StreamBeingCaptured_ThrowsBeforeTheLaunch()
    {
        var cuda = DiffPaths.Available.Where(static p => p.Path == DiffPath.Cuda).ToArray();
        Skip.If(cuda.Length == 0, "Only the CUDA launcher captures");
        cuda[0].Preflight?.Invoke();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        using var a = new GpuBuffer<int>(3);
        using var other = new GpuBuffer<int>(4);
        using var o = new GpuBuffer<int>(1);
        var proxy = a.ToProxy();
        var original = proxy;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream.Handle, CUstreamCaptureMode.ThreadLocal));
        Exception? thrown;
        try
        {
            thrown = Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchReassignKernelPtr(ref proxy,
                other.ToProxy(), o.ToProxy(), blockDimX: 1, hStream: stream.Handle));
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamEndCapture(stream.Handle, out var graph));
            if (graph != IntPtr.Zero)
            {
                CudaDriverApi.cuGraphDestroy(graph);
            }
        }

        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(
            "G#: kernel 'RefArrayArgumentDifferentialKernels.ReassignKernel' cannot be launched on a stream that is " +
            "being captured into a CUDA Graph: its ref/out parameter 'a' is read back after the launch. End the " +
            "capture first.",
            error.Message);
        Assert.Equal(original.Data, proxy.Data);
    }

    // Overlapping arguments make the launcher copy them as one group; the capture is rejected before that copy too
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ReassignBesideIn_OverlappingArgumentsOnACapturedStream_ThrowsBeforeTheGroupCopy()
    {
        var cuda = DiffPaths.Available.Where(static p => p.Path == DiffPath.Cuda).ToArray();
        Skip.If(cuda.Length == 0, "Only the CUDA launcher captures");
        cuda[0].Preflight?.Invoke();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        int[] a = [1, 2, 3];
        var original = a;
        int[] other = [5, 6, 7, 8];
        var o = new int[1];
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream.Handle, CUstreamCaptureMode.ThreadLocal));
        Exception? thrown;
        try
        {
            thrown = Record.Exception(() => RefArrayArgumentDifferentialKernels.LaunchReassignBesideInKernel(ref a,
                other, in other[1], o, blockDimX: 1, hStream: stream.Handle));
        }
        finally
        {
            CudaException.ThrowIfError(CudaDriverApi.cuStreamEndCapture(stream.Handle, out var graph));
            if (graph != IntPtr.Zero)
            {
                CudaDriverApi.cuGraphDestroy(graph);
            }
        }

        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Equal(
            "G#: kernel 'RefArrayArgumentDifferentialKernels.ReassignBesideInKernel' cannot be launched on a stream " +
            "that is being captured into a CUDA Graph: its ref/out parameter 'a' is read back after the launch. End " +
            "the capture first.",
            error.Message);
        Assert.Same(original, a);
    }
}
