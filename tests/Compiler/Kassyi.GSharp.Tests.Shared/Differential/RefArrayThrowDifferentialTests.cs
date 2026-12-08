#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Interop;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A <c>ref</c> or <c>out</c> array kernel parameter is an alias of the caller's variable in C#: what the kernel assigned
/// before it threw is what the variable holds when the exception arrives, and an <c>out</c> variable that the kernel did
/// not assign yet keeps its value. Several empty arrays among the arguments stay apart: the one the kernel assigned is
/// the one the caller gets. The oracle is C# itself.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class RefArrayThrowDifferentialTests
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

    private static string Describe(Exception? thrown) => thrown is null ? "nothing" : thrown.GetType().Name + ": " + thrown.Message;

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void AssignThenStop_RefArray_CallerHoldsTheAssignedArray(int fail)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            int[] other = [5, 6, 7, 8];
            var original = a;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayArgumentDifferentialKernels.LaunchAssignThenStopKernel(ref a, other, fail, blockDimX: 1)));
            Assert.True(ReferenceEquals(other, a),
                $"{path.Name}: a is {(ReferenceEquals(original, a) ? "the original array" : "another array")}");
            if (fail == 0)
            {
                Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
                continue;
            }

            Assert.IsType<InvalidOperationException>(thrown);
            Assert.Contains("assigned, then stopped", thrown.Message, StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void OutThenThrow_OutArray_CallerHoldsTheAssignedArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] src = [5, 6, 7, 8];
            int[]? dst = null;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutThenThrowKernel(src, out dst, blockDimX: 1)));
            Assert.True(ReferenceEquals(src, dst), $"{path.Name}: dst is {(dst is null ? "null" : "another array")}");
            Assert.IsType<InvalidOperationException>(thrown);
            Assert.Contains("assigned, then threw", thrown.Message, StringComparison.Ordinal);
        }
    }

    // The elements go back before the throw, and the variable holds the assigned array: both are visible in C#
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WriteAssignThenThrow_RefArray_ElementsAndVariableAreBothVisible()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            int[] other = [5, 6, 7, 8];
            var original = a;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchWriteAssignThenThrowKernel(ref a, other, blockDimX: 1)));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is not the other array");
            Assert.True(original is [99, 2, 3], $"{path.Name}: the original array is [{string.Join(", ", original)}]");
            Assert.Contains("written, assigned, then threw", Assert.IsType<InvalidOperationException>(thrown).Message,
                StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignNullThenThrow_RefArray_CallerHoldsNull()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[]? a = [1, 2, 3];
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchAssignNullThenThrowKernel(ref a, blockDimX: 1)));
            Assert.True(a is null, $"{path.Name}: a is not null");
            Assert.Contains("nulled, then threw", Assert.IsType<InvalidOperationException>(thrown).Message,
                StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void SliceThenThrow_RefSpan_CallerHoldsTheSlice()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var length = -1;
            var sameElement = false;
            Exception? thrown = null;
            path.Run(() =>
            {
                Span<int> s = data;
                try
                {
                    RefArrayThrowDifferentialKernels.LaunchSliceThenThrowKernel(ref s, blockDimX: 1);
                }
                catch (InvalidOperationException ex)
                {
                    thrown = ex;
                }

                length = s.Length;
                sameElement = s.Length > 0 && Unsafe.AreSame(ref s[0], ref data[1]);
            });
            Assert.Equal(2, length);
            Assert.True(sameElement, $"{path.Name}: the span does not start at element 1 of the caller's array");
            Assert.Contains("sliced, then threw", Assert.IsType<InvalidOperationException>(thrown).Message,
                StringComparison.Ordinal);
        }
    }

    // A Nullable slot (24 bytes): the value, or no value
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void NullableThenThrow_RefMemory_CallerHoldsTheAssignedValue(int mode)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] own = [1, 2, 3];
            int[] otherArray = [5, 6, 7, 8];
            Memory<int>? m = own;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchNullableThenThrowKernel(ref m, otherArray.AsMemory(), mode,
                    blockDimX: 1)));
            Assert.Contains("assigned, then threw", Assert.IsType<InvalidOperationException>(thrown).Message,
                StringComparison.Ordinal);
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

    // Every thread assigns the same array, so the slot does not depend on the order of the threads
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void EveryThreadAssignsOneThreadStops_RefArray_CallerHoldsTheAssignedArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            int[] other = [5, 6, 7, 8];
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchEveryThreadAssignsOneThreadStopsKernel(ref a, other,
                    blockDimX: 64)));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is not the other array");
            Assert.Contains("thread 5 stopped", Assert.IsType<InvalidOperationException>(thrown).Message,
                StringComparison.Ordinal);
        }
    }

    // One caller variable for both ref parameters: the assignment through the first is what the variable holds
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignFirstThenThrow_OneVariableForTwoParameters_VariableHoldsTheAssignedArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] x = [1, 2, 3];
            int[] first = [5, 6];
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchAssignFirstThenThrowKernel(ref x, ref x, first, blockDimX: 1)));
            Assert.True(ReferenceEquals(first, x), $"{path.Name}: x is not the first array");
            Assert.IsType<InvalidOperationException>(thrown);
        }
    }

    // An out variable that the kernel did not assign before it threw keeps the value it had
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void OutStopBeforeAssign_PreloadedVariable_KeepsItsValueOnAFailedLaunch(int fail)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] src = [5, 6, 7, 8];
            int[]? preloaded = [1, 2];
            var dst = preloaded;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutStopBeforeAssignKernel(src, out dst, fail, blockDimX: 1)));
            if (fail == 0)
            {
                Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
                Assert.True(ReferenceEquals(src, dst), $"{path.Name}: dst is not the source array");
                continue;
            }

            Assert.True(ReferenceEquals(preloaded, dst), $"{path.Name}: dst is {(dst is null ? "null" : "another array")}");
            Assert.Contains("stopped before assigning", Assert.IsType<InvalidOperationException>(thrown).Message,
                StringComparison.Ordinal);
        }
    }

    // The C# execution runs the kernel's own method on the caller's variable: nothing clears an out variable first
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void OutStopBeforeAssign_CSharpExecution_KeepsTheVariableOnAFailedLaunch(int fail)
    {
        using var scope = GpuExecution.Use(KernelExecution.CSharp);
        int[] src = [5, 6, 7, 8];
        int[]? preloaded = [1, 2];
        var dst = preloaded;
        var thrown = Record.Exception(() =>
            RefArrayThrowDifferentialKernels.LaunchOutStopBeforeAssignKernel(src, out dst, fail, blockDimX: 1));
        if (fail == 0)
        {
            Assert.True(thrown is null, $"threw {Describe(thrown)}");
            Assert.True(ReferenceEquals(src, dst), "dst is not the source array");
            return;
        }

        Assert.True(ReferenceEquals(preloaded, dst), "dst is not the array it had");
        Assert.Contains("stopped before assigning", Assert.IsType<InvalidOperationException>(thrown).Message,
            StringComparison.Ordinal);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void OutThenThrow_CSharpExecution_CallerHoldsTheAssignedArray()
    {
        using var scope = GpuExecution.Use(KernelExecution.CSharp);
        int[] src = [5, 6, 7, 8];
        int[]? dst = [1, 2];
        var thrown = Record.Exception(() =>
            RefArrayThrowDifferentialKernels.LaunchOutThenThrowKernel(src, out dst, blockDimX: 1));
        Assert.True(ReferenceEquals(src, dst), "dst is not the source array");
        Assert.Contains("assigned, then threw", Assert.IsType<InvalidOperationException>(thrown).Message,
            StringComparison.Ordinal);
    }

    // A variable that was null stays null
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OutStopBeforeAssign_NullVariable_StaysNullOnAFailedLaunch()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] src = [5, 6, 7, 8];
            int[]? dst = null;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutStopBeforeAssignKernel(src, out dst, 1, blockDimX: 1)));
            Assert.True(dst is null, $"{path.Name}: dst is not null");
            Assert.IsType<InvalidOperationException>(thrown);
        }
    }

    // fail -1 assigns null (no value), fail 0 a slice of the other memory, fail 1 stops before assigning
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void OutNullableStopBeforeAssign_PreloadedMemory_KeepsItOnlyWhenNothingWasAssigned(int fail)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] own = [1, 2, 3];
            int[] otherArray = [5, 6, 7, 8];
            Memory<int>? m = own;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutNullableStopBeforeAssignKernel(otherArray.AsMemory(), out m,
                    fail, blockDimX: 1)));
            switch (fail)
            {
                case < 0:
                    Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
                    Assert.True(m is null, $"{path.Name}: m has a value");
                    break;
                case 0:
                    Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
                    Assert.True(m is { } value && MemoryMarshal.TryGetArray<int>(value, out var segment) &&
                        ReferenceEquals(segment.Array, otherArray) && segment.Offset == 1 && segment.Count == 2,
                        $"{path.Name}: m is not elements 1 and 2 of the other array");
                    break;
                default:
                    Assert.IsType<InvalidOperationException>(thrown);
                    Assert.True(m is { } kept && MemoryMarshal.TryGetArray<int>(kept, out var keptSegment) &&
                        ReferenceEquals(keptSegment.Array, own) && keptSegment.Offset == 0 && keptSegment.Count == 3,
                        $"{path.Name}: m is not the memory it had");
                    break;
            }
        }
    }

    // The out array and the ref array are one variable: the kernel reads the caller's array through the ref parameter
    // until it assigns the out one, so a failed launch leaves the variable as it was and the kernel read its length
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void OutBesideRefStop_OneVariable_KernelReadsTheCallersArray(int fail)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] x = [1, 2, 3];
            var original = x;
            var o = new int[1];
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutBesideRefStopKernel(out x, ref x, o, fail, blockDimX: 1)));
            Assert.True(ReferenceEquals(original, x), $"{path.Name}: x is not the caller's array");
            Assert.True(o[0] == 3, $"{path.Name}: the kernel read the length {o[0]}, not 3");
            Assert.Equal(fail != 0, thrown is not null);
        }
    }

    // Two variables: the out variable keeps its value when the kernel stops before it assigns it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void OutBesideRefStop_TwoVariables_OutKeepsItsValueUnlessAssigned(int fail)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] source = [4, 5];
            int[]? preloaded = [1, 2, 3];
            var destination = preloaded;
            var o = new int[1];
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutBesideRefStopKernel(out destination, ref source, o, fail,
                    blockDimX: 1)));
            Assert.True(o[0] == 2, $"{path.Name}: the kernel read the length {o[0]}, not 2");
            Assert.Equal(fail != 0, thrown is not null);
            Assert.True(ReferenceEquals(fail == 0 ? source : preloaded, destination),
                $"{path.Name}: destination is not the expected array");
        }
    }

    // The array comes from a struct argument, which the native and CUDA launchers do not resolve yet: the exception is
    // still the kernel's own, not the one about an array that is not an argument, and the variable is left as it was
    // (the managed path runs the kernel's C#, so the caller's variable holds the held array there)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignHeldThenThrow_RefArray_ThrowsTheKernelsExceptionAndKeepsOrTakesTheArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] original = [1, 2, 3];
            var a = original;
            var holder = new RefArrayHolder { Items = [4, 5] };
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchAssignHeldThenThrowKernel(ref a, holder, blockDimX: 1)));
            Assert.True(thrown is not null && thrown.Message.Contains("held array assigned, then threw", StringComparison.Ordinal),
                $"{path.Name}: threw {Describe(thrown)}");
            var expected = path.Path == DiffPath.Managed ? holder.Items : original;
            Assert.True(ReferenceEquals(expected, a), $"{path.Name}: a is not the expected array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void OutHeldThenThrow_OutArray_ThrowsTheKernelsExceptionAndKeepsOrTakesTheArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new RefArrayHolder { Items = [4, 5] };
            int[]? preloaded = [1, 2];
            var dst = preloaded;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutHeldThenThrowKernel(out dst, holder, blockDimX: 1)));
            Assert.True(thrown is not null && thrown.Message.Contains("held array assigned, then threw", StringComparison.Ordinal),
                $"{path.Name}: threw {Describe(thrown)}");
            var expected = path.Path == DiffPath.Managed ? holder.Items : preloaded;
            Assert.True(ReferenceEquals(expected, dst), $"{path.Name}: dst is not the expected array");
        }
    }

    // One array object passed for two parameters is one array on the device as well, empty or not: a launch with a slot
    // must not give the two parameters two addresses
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(3, true)]
    [InlineData(3, false)]
    public void SameArray_OneObjectForTwoParameters_DeviceComparesThemEqualOnlyForOneObject(int length, bool same)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = new int[length];
            int[] second = new int[length];
            var o = new int[1];
            var a = first;
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchSameArrayKernel(ref a, same ? first : second, o,
                blockDimX: 1));
            Assert.True(o[0] == (same ? 1 : 0), $"{path.Name}: the kernel compared them as {o[0]}");
        }
    }

    // Three parameters: the device must compare the first with the third as C# does, so the third folds onto the first
    // parameter that holds its array and not onto a parameter that itself folded
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 1, 1)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 1, 2)]
    public void SameOfThree_EmptyArraysOfThreeParameters_DeviceComparesAsC(int a, int b, int c)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0], new int[0]];
            var variable = arrays[a];
            var o = new int[3];
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchSameOfThreeKernel(ref variable, arrays[b],
                arrays[c], o, blockDimX: 1));
            int[] expected = [a == c ? 1 : 0, b == c ? 1 : 0, a == b ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o), $"{path.Name}: compared {string.Join(",", o)}, C# {string.Join(",", expected)}");
        }
    }

    // An empty array that a struct argument holds has the plain empty address, which no parameter's own address is: the
    // device compares the first array, the ref array at ordinal 1 and the held array as C# does, for every choice of one
    // of three empty arrays for each of them (27 combinations, all three comparisons)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SameHeld_EmptyArraysInRefArrayAndStruct_DeviceComparesAsC()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            for (var first = 0; first < 3; first++)
            {
                for (var a = 0; a < 3; a++)
                {
                    for (var held = 0; held < 3; held++)
                    {
                        int[][] arrays = [new int[0], new int[0], new int[0]];
                        var variable = arrays[a];
                        var holder = new RefArrayHolder { Items = arrays[held] };
                        var o = new int[3];
                        path.Run(() => RefArrayThrowDifferentialKernels.LaunchSameHeldKernel(arrays[first], ref variable,
                            holder, o, blockDimX: 1));
                        int[] expected = [a == held ? 1 : 0, first == held ? 1 : 0, first == a ? 1 : 0];
                        Assert.True(expected.AsSpan().SequenceEqual(o),
                            $"{path.Name} (first {first}, a {a}, held {held}): compared {string.Join(",", o)}, C# {string.Join(",", expected)}");
                    }
                }
            }
        }
    }

    // The same four structs deep: no limit on how far down the launcher looks for the array that a struct holds
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public void SameDeep_EmptyArrayFourStructsDeep_DeviceComparesAsC(int a, int held)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var variable = arrays[a];
            var deep = new RefArrayDeep4 { A = new RefArrayDeep3 { B = new RefArrayDeep2 { C = new RefArrayDeep1 { Items = arrays[held] } } } };
            var o = new int[1];
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchSameDeepKernel(ref variable, deep, o, blockDimX: 1));
            Assert.True(o[0] == (a == held ? 1 : 0), $"{path.Name} (a {a}, held {held}): compared {o[0]}");
        }
    }

    // The array in a Nullable field of a struct argument: read when the field has a value, and a field without one holds
    // no array
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0, 0, true)]
    [InlineData(0, 1, 1, true)]
    [InlineData(0, 1, 0, true)]
    [InlineData(1, 1, 1, true)]
    [InlineData(0, 1, 1, false)]
    public void SameHeldNullable_EmptyArrayInANullableField_DeviceComparesAsC(int first, int a, int held, bool hasValue)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var variable = arrays[a];
            var holder = new RefArrayNullableHolder { Inner = hasValue ? new RefArrayHolder { Items = arrays[held] } : null };
            var o = new int[4];
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchSameHeldNullableKernel(arrays[first], ref variable, holder,
                o, blockDimX: 1));
            int[] expected = [hasValue && a == held ? 1 : 0, hasValue && first == held ? 1 : 0, first == a ? 1 : 0, hasValue ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o),
                $"{path.Name} (first {first}, a {a}, held {held}, has value {hasValue}): compared {string.Join(",", o)}, C# {string.Join(",", expected)}");
        }
    }

    // The launcher of an out array synchronizes to read the slot back, which a stream being captured into a graph
    // cannot do: it rejects the launch first (ArrayReferenceMatch.ThrowIfCapturing, before anything is allocated), so
    // the unassigned marker that the capture would leave in the read-back buffer is never resolved (no OutNotAssigned),
    // and the out variable that the launcher had cleared keeps the value it had, as it does in C# when the callee throws
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void OutStopBeforeAssign_StreamBeingCaptured_ThrowsTheCaptureErrorAndKeepsTheVariable()
    {
        var cuda = DiffPaths.Available.Where(static p => p.Path == DiffPath.Cuda).ToArray();
        Skip.If(cuda.Length == 0, "Only the CUDA launcher captures");
        cuda[0].Preflight?.Invoke();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var stream = new CudaStream();
        int[] source = [5, 6, 7];
        int[] own = [1, 2];
        var dst = own;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream.Handle, CUstreamCaptureMode.ThreadLocal));
        Exception? thrown;
        CUresult endCapture;
        try
        {
            thrown = Record.Exception(() => RefArrayThrowDifferentialKernels.LaunchOutStopBeforeAssignKernel(source,
                out dst, 0, blockDimX: 1, hStream: stream.Handle));
        }
        finally
        {
            // Recorded, not thrown: a launcher that invalidated the capture makes this fail, and its error would replace
            // the assertion that says what went wrong
            endCapture = CudaDriverApi.cuStreamEndCapture(stream.Handle, out var graph);
            if (graph != IntPtr.Zero)
            {
                CudaDriverApi.cuGraphDestroy(graph);
            }
        }

        var error = Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("cannot be launched on a stream that is being captured into a CUDA Graph", error.Message,
            StringComparison.Ordinal);
        Assert.True(ReferenceEquals(own, dst), "dst is not the array it had");
        CudaException.ThrowIfError(endCapture);
    }

    // A nullable out parameter that gets no value, in every form of the kernel: null, whether or not the launch failed
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OutNullableForms_NoValueOrAValue_CallerGetsWhatTheKernelAssigned(int mode)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] own = [1, 2, 3];
            int[] otherArray = [5, 6, 7, 8];
            Memory<int>? m = own;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutNullableFormsKernel(otherArray.AsMemory(), out m, mode,
                    blockDimX: 1)));
            Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
            if (mode < 2)
            {
                Assert.True(m is null, $"{path.Name}: m has a value");
                continue;
            }

            Assert.True(m is { } value && MemoryMarshal.TryGetArray<int>(value, out var segment) &&
                ReferenceEquals(segment.Array, otherArray) && segment.Offset == 0 && segment.Count == 4,
                $"{path.Name}: m is not the other memory");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OutNullableThroughFunction_DeviceFunctionAssignsNull_CallerGetsNull()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            Memory<int>? m = new int[] { 1, 2, 3 };
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchOutNullableThroughFunctionKernel(out m, blockDimX: 1)));
            Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
            Assert.True(m is null, $"{path.Name}: m has a value");
        }
    }

    // A launch with a zero dimension is rejected before anything runs, so an out array is never read as unassigned
    // after a launch that ended without error; the variable keeps its value
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OutPick_ZeroLaunchDimension_ThrowsArgumentOutOfRangeAndKeepsTheVariable(int zeroed)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] src = [5, 6];
            int[]? preloaded = [1, 2];
            var dst = preloaded;
            var thrown = Record.Exception(() => path.Run(() =>
            {
                if (zeroed == 0)
                {
                    RefArrayArgumentDifferentialKernels.LaunchPickKernel(src, out dst, gridDimX: 0, blockDimX: 1);
                }
                else if (zeroed == 1)
                {
                    RefArrayArgumentDifferentialKernels.LaunchPickKernel(src, out dst, blockDimX: 0);
                }
                else
                {
                    RefArrayArgumentDifferentialKernels.LaunchPickKernel(src, out dst, gridDimZ: 0, blockDimX: 1);
                }
            }));
            Assert.IsType<ArgumentOutOfRangeException>(thrown);
            Assert.True(ReferenceEquals(preloaded, dst), $"{path.Name}: dst changed");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void Choose_TwoEmptyArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = new int[0];
            int[] second = new int[0];
            int[]? chosen = null;
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchChooseKernel(first, second, useSecond, out var picked,
                    blockDimX: 1);
                chosen = picked;
            });
            Assert.True(ReferenceEquals(useSecond != 0 ? second : first, chosen),
                $"{path.Name}: chosen is not the {(useSecond != 0 ? "second" : "first")} array");
        }
    }

    // The same empty array twice: either argument is that array
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Choose_OneEmptyArrayTwice_CallerGetsThatArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] empty = new int[0];
            int[]? chosen = null;
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchChooseKernel(empty, empty, 1, out var picked, blockDimX: 1);
                chosen = picked;
            });
            Assert.True(ReferenceEquals(empty, chosen), $"{path.Name}: chosen is not the empty array");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ChooseOfFour_EmptyArraysAndOneWithElements_CallerGetsTheChosenOne(int pick)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arguments = [new int[0], new int[0], [7, 8], new int[0]];
            int[]? chosen = null;
            path.Run(() =>
            {
                RefArrayThrowDifferentialKernels.LaunchChooseOfFourKernel(arguments[0], arguments[1], arguments[2],
                    arguments[3], pick, out var picked, blockDimX: 1);
                chosen = picked;
            });
            Assert.True(ReferenceEquals(arguments[pick], chosen), $"{path.Name}: chosen is not argument {pick}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ChooseOfThree_ThreeEmptyArrays_CallerGetsTheChosenOne(int pick)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arguments = [new int[0], new int[0], new int[0]];
            int[]? chosen = null;
            path.Run(() =>
            {
                RefArrayThrowDifferentialKernels.LaunchChooseOfThreeKernel(arguments[0], arguments[1], arguments[2],
                    pick, out var picked, blockDimX: 1);
                chosen = picked;
            });
            Assert.True(ReferenceEquals(arguments[pick], chosen), $"{path.Name}: chosen is not argument {pick}");
        }
    }

    // A null argument stays null beside another null one: the empty-array address is not given to a null array
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void Choose_TwoNullArrays_CallerGetsNull(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[]? chosen = [9];
            path.Run(() =>
            {
                RefArrayArgumentDifferentialKernels.LaunchChooseKernel(null!, null!, useSecond, out var picked,
                    blockDimX: 1);
                chosen = picked;
            });
            Assert.True(chosen is null, $"{path.Name}: chosen is not null");
        }
    }

    // The same empty array for three parameters and another for the fourth: the device sees one array and one other
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ChooseOfFour_SameEmptyArrayForSeveralParameters_CallerGetsTheChosenOne(int pick)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] shared = new int[0];
            int[] other = new int[0];
            int[][] arguments = [shared, other, shared, shared];
            int[]? chosen = null;
            path.Run(() =>
            {
                RefArrayThrowDifferentialKernels.LaunchChooseOfFourKernel(arguments[0], arguments[1], arguments[2],
                    arguments[3], pick, out var picked, blockDimX: 1);
                chosen = picked;
            });
            Assert.True(ReferenceEquals(arguments[pick], chosen), $"{path.Name}: chosen is not argument {pick}");
        }
    }

    // The ref array itself is empty, and so is the argument it gets
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Reassign_EmptyRefArrayAndEmptyOther_CallerGetsTheOther()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = new int[0];
            int[] other = new int[0];
            path.Run(() => RefArrayArgumentDifferentialKernels.LaunchReassignKernel(ref a, other, new int[1],
                blockDimX: 1));
            Assert.True(ReferenceEquals(other, a), $"{path.Name}: a is not the other empty array");
        }
    }

    // pick 0 and 1 are the empty arrays, 2 assigns null
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ChooseNullable_EmptyArraysOrNull_CallerGetsTheChosenOne(int pick)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = new int[0];
            int[] second = new int[0];
            int[]? dst = [9];
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchChooseNullableKernel(first, second, pick, ref dst,
                blockDimX: 1));
            Assert.True(pick == 2 ? dst is null : ReferenceEquals(pick == 0 ? first : second, dst),
                $"{path.Name}: dst is not the expected value");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseSegment_SegmentsOverDistinctEmptyArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] firstArray = new int[0];
            int[] secondArray = new int[0];
            ArraySegment<int> dst = default;
            path.Run(() =>
            {
                RefArrayThrowDifferentialKernels.LaunchChooseSegmentKernel(new ArraySegment<int>(firstArray),
                    new ArraySegment<int>(secondArray), useSecond, out var picked, blockDimX: 1);
                dst = picked;
            });
            Assert.True(ReferenceEquals(useSecond != 0 ? secondArray : firstArray, dst.Array),
                $"{path.Name}: the segment is over the wrong array");
            Assert.Equal(0, dst.Count);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseMemory_NullableMemoryOverDistinctEmptyArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] firstArray = new int[0];
            int[] secondArray = new int[0];
            Memory<int>? dst = new int[] { 1 };
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchChooseMemoryKernel(firstArray.AsMemory(),
                secondArray.AsMemory(), useSecond, ref dst, blockDimX: 1));
            Assert.True(dst is { } value && MemoryMarshal.TryGetArray<int>(value, out var segment) &&
                ReferenceEquals(segment.Array, useSecond != 0 ? secondArray : firstArray) && segment.Count == 0,
                $"{path.Name}: the memory is over the wrong array");
        }
    }

    // A slice of length 0 at the end of an array lies within that array, at offset Length
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SliceTail_RefSpan_CallerGetsTheEmptySpanAtTheEnd()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var length = -1;
            var atEnd = false;
            path.Run(() =>
            {
                Span<int> s = data;
                RefArrayThrowDifferentialKernels.LaunchSliceTailKernel(ref s, blockDimX: 1);
                length = s.Length;
                atEnd = Unsafe.AreSame(ref MemoryMarshal.GetReference(s),
                    ref MemoryMarshal.GetReference(data.AsSpan(data.Length)));
            });
            Assert.Equal(0, length);
            Assert.True(atEnd, $"{path.Name}: the span is not at the end of the caller's array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SegmentTail_RefSegment_CallerGetsTheEmptySegmentAtTheEnd()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] data = [10, 11, 12, 13];
            var s = new ArraySegment<int>(data);
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchSegmentTailKernel(ref s, blockDimX: 1));
            Assert.True(ReferenceEquals(data, s.Array), $"{path.Name}: the segment is over another array");
            Assert.Equal(4, s.Offset);
            Assert.Equal(0, s.Count);
        }
    }

    // Two span arguments over distinct empty arrays: the caller's span is over the one the kernel chose
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseSpan_SpansOverDistinctEmptyArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            int[] firstArray = new int[0];
            int[] secondArray = new int[0];
            var overFirst = false;
            var overSecond = false;
            var length = -1;
            path.Run(() =>
            {
                Span<int> dst = new int[] { 1 };
                RefArrayThrowDifferentialKernels.LaunchChooseSpanKernel(firstArray, secondArray, useSecond, ref dst,
                    blockDimX: 1);
                overFirst = Unsafe.AreSame(ref MemoryMarshal.GetReference(dst),
                    ref MemoryMarshal.GetArrayDataReference(firstArray));
                overSecond = Unsafe.AreSame(ref MemoryMarshal.GetReference(dst),
                    ref MemoryMarshal.GetArrayDataReference(secondArray));
                length = dst.Length;
            });
            Assert.Equal(0, length);
            Assert.True(useSecond != 0 ? overSecond && !overFirst : overFirst && !overSecond,
                $"{path.Name}: the span is over the wrong array (first {overFirst}, second {overSecond})");
        }
    }

    // Two Nullable memory arguments over distinct empty arrays: the caller's memory is over the one the kernel chose
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseOfNullableMemories_MemoriesOverDistinctEmptyArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] firstArray = new int[0];
            int[] secondArray = new int[0];
            Memory<int>? dst = new int[] { 1 };
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchChooseOfNullableMemoriesKernel(firstArray.AsMemory(),
                secondArray.AsMemory(), useSecond, ref dst, blockDimX: 1));
            Assert.True(dst is { } value && MemoryMarshal.TryGetArray<int>(value, out var segment) &&
                ReferenceEquals(segment.Array, useSecond != 0 ? secondArray : firstArray) && segment.Count == 0,
                $"{path.Name}: the memory is over the wrong array");
        }
    }

    // One variable for two out arrays: C# assigns it through the first parameter before the kernel throws, so the
    // caller holds that array, and the second parameter, never assigned, does not take it back
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    public void TwoOut_OneVariableForBoth_CallerHoldsTheAssignedArray(int fail)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            int[] source = [5, 6];
            int[] prior = [9];
            var x = prior;
            var thrown = Record.Exception(() => path.Run(() =>
                RefArrayThrowDifferentialKernels.LaunchTwoOutKernel(source, out x, out x, fail, blockDimX: 1)));
            Assert.True(ReferenceEquals(source, x),
                $"{path.Name}: x is {(ReferenceEquals(prior, x) ? "the prior array" : x is null ? "null" : "another array")}");
            if (fail == 0)
            {
                Assert.True(thrown is null, $"{path.Name}: threw {Describe(thrown)}");
                continue;
            }

            Assert.IsType<InvalidOperationException>(thrown);
            Assert.Contains("assigned a, then threw", thrown.Message, StringComparison.Ordinal);
        }
    }

    // The array that a Nullable struct argument holds: the same empty array compares equal to the ref array, a
    // different one unequal
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void SameNullableHolder_EmptyArrayInANullableStructArgument_DeviceComparesAsC(bool same)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var empty = new int[0];
            var variable = empty;
            RefArrayHolder? holder = new RefArrayHolder { Items = same ? empty : new int[0] };
            var o = new int[1];
            path.Run(() => RefArrayThrowDifferentialKernels.LaunchSameNullableHolderKernel(ref variable, holder, o,
                blockDimX: 1));
            Assert.True(o[0] == (same ? 1 : 0), $"{path.Name} (same {same}): compared {o[0]}");
        }
    }
}
