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
/// Empty arrays keep their identity on every path: the same object compares equal and two different empty arrays do
/// not, whether an argument, a field (private, nested, in a <c>Nullable</c>) or an element of a struct array holds them,
/// with or without a <c>ref</c> array in the launch, and a <c>ref</c> array gets the one the kernel assigned. The oracle
/// is C# itself, computed from which arrays the test made the same object.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class EmptyArrayIdentityDifferentialTests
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

    // A held array that no argument names is found by its address in the launch's table, which only the CUDA launcher has:
    // the native CPU launcher gives every empty array one address and throws where C# assigns a held array
    private static DiffPathRunner[] CudaPaths()
    {
        var paths = DiffPaths.Available.Where(static p => p.Path == DiffPath.Cuda).ToArray();
        Skip.If(paths.Length == 0, "No CUDA path in this build");
        return paths;
    }

    private static string Show(int[] values) => string.Join(",", values);

    // Three choices among two empty arrays: index 0 and 1 are two objects, so equal indices are one object
    public static TheoryData<int, int, int> ThreeOfTwo => new()
    {
        { 0, 0, 0 },
        { 0, 0, 1 },
        { 0, 1, 0 },
        { 0, 1, 1 },
        { 1, 0, 0 },
    };

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    [InlineData(-1, -1)]
    public void CompareTwo_EmptyArgumentsWithoutARefArray_DeviceComparesAsC(int x, int y)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var first = x < 0 ? null : arrays[x];
            var second = y < 0 ? null : arrays[y];
            var o = new int[1];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareTwoKernel(first, second, o, blockDimX: 1));
            var expected = ReferenceEquals(first, second) ? 1 : 0;
            Assert.True(o[0] == expected, $"{path.Name} (x {x}, y {y}): compared {o[0]}, C# {expected}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ThreeOfTwo))]
    public void CompareElements_EmptyArraysOfAStructArray_DeviceComparesAsC(int x, int h0, int h1)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            EmptyIdentityHolder[] hs = [new() { Items = arrays[h0] }, new() { Items = arrays[h1] }];
            var o = new int[3];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareElementsKernel(arrays[x], hs, o, blockDimX: 1));
            int[] expected = [x == h0 ? 1 : 0, x == h1 ? 1 : 0, h0 == h1 ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o),
                $"{path.Name} (x {x}, held {h0},{h1}): compared {Show(o)}, C# {Show(expected)}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ThreeOfTwo))]
    public void ComparePrivate_EmptyArraysOfPrivateFields_DeviceComparesAsC(int x, int f, int s)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var h = new EmptyIdentityPrivateHolder(arrays[f], arrays[s]);
            var o = new int[3];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchComparePrivateKernel(arrays[x], h, o, blockDimX: 1));
            int[] expected = [x == f ? 1 : 0, x == s ? 1 : 0, f == s ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o),
                $"{path.Name} (x {x}, fields {f},{s}): compared {Show(o)}, C# {Show(expected)}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ThreeOfTwo))]
    public void CompareNested_EmptyArraysOfNestedStructs_DeviceComparesAsC(int x, int inner, int deeper)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var outer = new EmptyIdentityOuter
            {
                Inner = new EmptyIdentityHolder { Items = arrays[inner] },
                Second = new EmptyIdentityMiddle { Inner = new EmptyIdentityHolder { Items = arrays[deeper] } }
            };
            var o = new int[3];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareNestedKernel(arrays[x], outer, o, blockDimX: 1));
            int[] expected = [x == inner ? 1 : 0, x == deeper ? 1 : 0, inner == deeper ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o),
                $"{path.Name} (x {x}, held {inner},{deeper}): compared {Show(o)}, C# {Show(expected)}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ThreeOfTwo))]
    public void CompareNullable_EmptyArraysOfNullableStructs_DeviceComparesAsC(int x, int h, int n)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            EmptyIdentityHolder? holder = new EmptyIdentityHolder { Items = arrays[h] };
            var nested = new EmptyIdentityNullableHolder { Inner = new EmptyIdentityHolder { Items = arrays[n] } };
            var o = new int[3];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareNullableKernel(arrays[x], holder, nested, o,
                blockDimX: 1));
            int[] expected = [x == h ? 1 : 0, x == n ? 1 : 0, h == n ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o),
                $"{path.Name} (x {x}, held {h},{n}): compared {Show(o)}, C# {Show(expected)}");
        }
    }

    // The kernel assigns the argument that is the struct's second array: the caller gets that array, not the first one
    // with an empty array's address
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void AssignBesideHeld_ArgumentIsTheSecondHeldArray_CallerGetsThatArray(int source)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var target = arrays[0];
            var src = arrays[source];
            var h = new EmptyIdentityPair { A = arrays[0], B = arrays[1] };
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchAssignBesideHeldKernel(h, src, ref target, new int[1],
                blockDimX: 1));
            Assert.True(ReferenceEquals(src, target),
                $"{path.Name} (source {source}): the caller holds {(ReferenceEquals(target, arrays[0]) ? "A" : ReferenceEquals(target, arrays[1]) ? "B" : "another array")}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ThreeOfTwo))]
    public void CompareRefWithPair_EmptyArraysInARefLaunch_DeviceComparesAsC(int x, int a, int b)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[][] arrays = [new int[0], new int[0]];
            var variable = arrays[x];
            var h = new EmptyIdentityPair { A = arrays[a], B = arrays[b] };
            var o = new int[3];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareRefWithPairKernel(ref variable, h, o,
                blockDimX: 1));
            int[] expected = [x == a ? 1 : 0, x == b ? 1 : 0, a == b ? 1 : 0];
            Assert.True(expected.AsSpan().SequenceEqual(o),
                $"{path.Name} (x {x}, held {a},{b}): compared {Show(o)}, C# {Show(expected)}");
            Assert.Same(arrays[x], variable);
        }
    }

    // More distinct empty arrays than addresses below the null partition's end: the rest come from a chunk the launch
    // allocates, which keeps them apart and is freed when the launch ends
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(300, 0)]
    [InlineData(300, 1)]
    [InlineData(600, 1)]
    public void ManyHeld_MoreEmptyArraysThanTheNullPartitionHolds_StayApartAndTheChunksAreFreed(int count, int pick)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var hs = new EmptyIdentityHolder[count];
            for (var i = 0; i < count; i++)
            {
                hs[i].Items = new int[0];
            }

            var x = hs[count - 1].Items;
            var y = new int[0];
            var t = new int[0];
            var o = new int[4];
            var before = EmptyArrayAddresses.ChunkTotals;
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchManyHeldKernel(hs, x, y, pick, ref t, o,
                blockDimX: 1));
            var after = EmptyArrayAddresses.ChunkTotals;
            int[] expected = [0, 1, 0, 0];
            Assert.True(expected.AsSpan().SequenceEqual(o), $"{path.Name} ({count}): compared {Show(o)}, C# {Show(expected)}");
            Assert.Same(pick != 0 ? y : x, t);
            Assert.Equal(after.Allocated - before.Allocated, after.Freed - before.Freed);
            if (path.Path == DiffPath.Cuda)
            {
                // 254 addresses lie below the partition's end, 256 in each chunk
                var chunks = (count + 2 - 254 + 255) / 256;
                Assert.Equal(chunks, after.Allocated - before.Allocated);
            }
        }
    }

    // The probes of the review: the same empty array held where the launcher once could not name it compares equal, a
    // different one does not
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void RefWithHeld_SameOrAnotherEmptyArray_DeviceComparesAsC(bool same)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var expected = same ? 1 : 0;

            var e = new int[0];
            var a = e;
            EmptyIdentityHolder[] hs = [new() { Items = same ? e : new int[0] }];
            var o = new int[1];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchRefWithElementKernel(ref a, hs, o, blockDimX: 1));
            Assert.True(o[0] == expected, $"{path.Name} struct array element (same {same}): compared {o[0]}");

            var h = new EmptyIdentityPrivateHolder(same ? e : new int[0], new int[0]);
            o[0] = -1;
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchRefWithPrivateKernel(ref a, h, o, blockDimX: 1));
            Assert.True(o[0] == expected, $"{path.Name} private field (same {same}): compared {o[0]}");

            EmptyIdentityHolder? nullable = new EmptyIdentityHolder { Items = same ? e : new int[0] };
            o[0] = -1;
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchRefWithNullableKernel(ref a, nullable, o, blockDimX: 1));
            Assert.True(o[0] == expected, $"{path.Name} Nullable argument (same {same}): compared {o[0]}");
            Assert.Same(e, a);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseSpan_TwoEmptySpansOverTwoArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            var firstArray = new int[0];
            var secondArray = new int[0];
            var gotFirst = false;
            var gotSecond = false;
            var length = -1;
            path.Run(() =>
            {
                Span<int> dst = new int[] { 1 };
                EmptyArrayIdentityDifferentialKernels.LaunchChooseSpanKernel(firstArray, secondArray, useSecond, ref dst,
                    blockDimX: 1);
                gotFirst = Unsafe.AreSame(ref MemoryMarshal.GetReference(dst), ref MemoryMarshal.GetArrayDataReference(firstArray));
                gotSecond = Unsafe.AreSame(ref MemoryMarshal.GetReference(dst), ref MemoryMarshal.GetArrayDataReference(secondArray));
                length = dst.Length;
            });
            Assert.True(length == 0 && (useSecond != 0 ? gotSecond && !gotFirst : gotFirst && !gotSecond),
                $"{path.Name} (second {useSecond}): first {gotFirst}, second {gotSecond}, length {length}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseMemory_TwoEmptyMemoriesOverTwoArrays_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var firstArray = new int[0];
            var secondArray = new int[0];
            Memory<int>? dst = new int[] { 1 };
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchChooseMemoryKernel(firstArray.AsMemory(),
                secondArray.AsMemory(), useSecond, ref dst, blockDimX: 1));
            var array = dst is { } value && MemoryMarshal.TryGetArray<int>(value, out var segment) ? segment.Array : null;
            Assert.Same(useSecond != 0 ? secondArray : firstArray, array);
        }
    }

    // The second array of the struct is no argument of the launch: the caller gets that array, not the first one or a
    // fresh one
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignHeldOnly_SecondArrayOfAStructArgument_CallerGetsThatArray()
    {
        foreach (var path in CudaPaths())
        {
            path.Preflight?.Invoke();
            var a = new int[0];
            var b = new int[0];
            var t = a;
            var h = new EmptyIdentityPair { A = a, B = b };
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchAssignHeldOnlyKernel(h, ref t, blockDimX: 1));
            Assert.True(ReferenceEquals(b, t),
                $"{path.Name}: the caller holds {(ReferenceEquals(t, a) ? "A" : ReferenceEquals(t, b) ? "B" : "another array")}");
        }
    }

    // 254 held arrays fill the addresses below the null partition, so the ones past them take addresses from a chunk
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(3)]
    [InlineData(254)]
    [InlineData(255)]
    [InlineData(600)]
    public void AssignLastHeld_ArrayOfAStructArrayElement_CallerGetsThatArray(int count)
    {
        foreach (var path in CudaPaths())
        {
            path.Preflight?.Invoke();
            var hs = new EmptyIdentityHolder[count];
            for (var i = 0; i < count; i++)
            {
                hs[i].Items = new int[0];
            }

            var t = hs[0].Items;
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchAssignLastHeldKernel(hs, ref t, blockDimX: 1));
            Assert.True(ReferenceEquals(hs[count - 1].Items, t),
                $"{path.Name} ({count}): the caller holds {(ReferenceEquals(t, hs[0].Items) ? "the first" : "another")} array");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignHeldOnlyOut_SecondArrayOfAStructArgument_CallerGetsThatArray()
    {
        foreach (var path in CudaPaths())
        {
            path.Preflight?.Invoke();
            var a = new int[0];
            var b = new int[0];
            var h = new EmptyIdentityPair { A = a, B = b };
            int[] t = [];
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchAssignHeldOnlyOutKernel(h, out t, blockDimX: 1));
            Assert.True(ReferenceEquals(b, t),
                $"{path.Name}: the caller holds {(ReferenceEquals(t, a) ? "A" : ReferenceEquals(t, b) ? "B" : "another array")}");
        }
    }

    // The span argument is the 255th distinct empty value of the launch, so it lies at the first address of a chunk that
    // the launch allocates right after the argument's region: the end of that region must not be mistaken for it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(0)]
    public void AssignChunkBase_EmptySpanAtTheEndOfAnArgumentRegion_CallerGetsTheAssignedOne(int pick)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            for (var trial = 0; trial < 8; trial++)
            {
                var hs = new EmptyIdentityHolder[254];
                for (var i = 0; i < hs.Length; i++)
                {
                    hs[i].Items = new int[0];
                }

                var arr = new int[16384];
                var e = new int[0];
                var isTail = false;
                var isEmptyArray = false;
                path.Run(() =>
                {
                    Span<int> dst = new int[] { 1 };
                    EmptyArrayIdentityDifferentialKernels.LaunchAssignChunkBaseKernel(hs, arr, e, pick, ref dst, blockDimX: 1);
                    isTail = Unsafe.AreSame(ref MemoryMarshal.GetReference(dst),
                        ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(arr), arr.Length));
                    isEmptyArray = Unsafe.AreSame(ref MemoryMarshal.GetReference(dst), ref MemoryMarshal.GetArrayDataReference(e));
                });
                Assert.True(pick != 0 ? isEmptyArray && !isTail : isTail && !isEmptyArray,
                    $"{path.Name} (pick {pick}, trial {trial}): end of arr {isTail}, the empty array {isEmptyArray}");
            }
        }
    }

    // Two empty segments over one array at different offsets are two values in C#, as over two arrays
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void ChooseSegment_TwoEmptySegmentsAtTwoOffsets_CallerGetsTheChosenOne(int useSecond)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] array = [1, 2, 3, 4];
            var first = new ArraySegment<int>(array, 1, 0);
            var second = new ArraySegment<int>(array, 3, 0);
            var dst = new ArraySegment<int>(array, 0, 1);
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchChooseSegmentKernel(first, second, useSecond, ref dst,
                blockDimX: 1));
            Assert.Same(array, dst.Array);
            Assert.Equal(0, dst.Count);
            Assert.Equal(useSecond != 0 ? 3 : 1, dst.Offset);
        }
    }

    // Two different empty buffers are two arrays, and one buffer passed twice is one array, as the native path compares
    // the pinned host memory of a fallback buffer
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(true)]
    [InlineData(false)]
    public void CompareTwoPtr_EmptyBuffers_DeviceComparesThemAsTwoArrays(bool same)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            Skip.If(path.Path == DiffPath.Native && !GpuKernelLoader.IsCpuFallbackMode,
                "A GpuBuffer holds device memory, which the native path cannot read");
            using var x = new GpuBuffer<int>(0);
            using var other = new GpuBuffer<int>(0);
            using var o = new GpuBuffer<int>(1);
            var y = same ? x : other;
            path.Run(() => EmptyArrayIdentityDifferentialKernels.LaunchCompareTwoKernelPtr(x.ToProxy(), y.ToProxy(),
                o.ToProxy(), blockDimX: 1));
            var outs = new int[1];
            o.CopyToHost(outs);
            Assert.True(outs[0] == (same ? 1 : 0), $"{path.Name} (same {same}): compared {outs[0]}");
        }
    }
}
