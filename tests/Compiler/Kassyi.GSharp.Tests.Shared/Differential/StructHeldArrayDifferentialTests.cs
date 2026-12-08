#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// An array that a struct argument holds means what it means in a C# call on every path: a <c>ref</c> / <c>out</c>
/// array parameter can take it (or a slice of it), and an array field that the kernel assigns holds, afterwards, the
/// array the kernel assigned, while the elements the kernel wrote reach every array they belong to. The oracle is C#
/// itself: the expected values and identities are those a C# call of the kernel's body gives.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class StructHeldArrayDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignNestedHeld_ArrayOfAStructInAStruct_CallerGetsTheHeldArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            var outer = new HeldArrayOuter
            {
                Floats = [0.5f],
                Inner = new HeldArrayPair { Items = [4, 5], Other = [6] }
            };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignNestedHeldKernel(ref a, outer, blockDimX: 1));
            Assert.True(ReferenceEquals(outer.Inner.Items, a), $"{path.Name}: a is not outer.Inner.Items");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignElementHeld_ArrayOfTheSecondElement_CallerGetsThatArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            HeldArrayPair[] pairs =
            [
                new() { Items = [4, 5], Other = [6] },
                new() { Items = [7, 8], Other = [9] }
            ];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignElementHeldKernel(ref a, pairs, blockDimX: 1));
            Assert.True(ReferenceEquals(pairs[1].Items, a), $"{path.Name}: a is not pairs[1].Items");
        }
    }

    // The managed path runs the kernel's C#, which a ref struct parameter cannot reach from the GPU threads
    private static DiffPathRunner[] NativePaths()
    {
        var paths = DiffPaths.Available.Where(static p => p.Path != DiffPath.Managed).ToArray();
        Skip.If(paths.Length == 0, "No native or CUDA path in this build");
        return paths;
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignHeldSlice_SpanOfAHeldArray_CallerGetsTheSlice()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [4, 5, 6, 7], Other = [8] };
            int[] own = [1, 2, 3];
            var length = -1;
            var sameElement = false;
            path.Run(() =>
            {
                Span<int> a = own;
                StructHeldArrayDifferentialKernels.LaunchAssignHeldSliceKernel(ref a, pair, blockDimX: 1);
                length = a.Length;
                sameElement = a.Length > 0 && Unsafe.AreSame(ref a[0], ref pair.Items[1]);
            });
            Assert.Equal(2, length);
            Assert.True(sameElement, $"{path.Name}: the span does not start at element 1 of pair.Items");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignHeldSegment_SliceOfAHeldArray_CallerGetsTheSlice()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ArraySegment<int> a = new int[] { 1, 2, 3 };
            var pair = new HeldArrayPair { Items = [4, 5, 6, 7], Other = [8] };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignHeldSegmentKernel(ref a, pair, blockDimX: 1));
            Assert.True(ReferenceEquals(pair.Items, a.Array), $"{path.Name}: the segment is not over pair.Items");
            Assert.Equal((1, 2), (a.Offset, a.Count));
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void PickHeld_OutParameter_CallerGetsTheSecondHeldArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [4, 5], Other = [6, 7] };
            int[]? picked = null;
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchPickHeldKernel(pair, out picked, blockDimX: 1));
            Assert.True(ReferenceEquals(pair.Other, picked), $"{path.Name}: picked is not pair.Other");
        }
    }

    // A field that is longer than the array the kernel assigns to it: the launcher must neither copy the assigned
    // array's elements into the field's former array nor read past the assigned array
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(4)]
    [InlineData(4096)]
    public void AssignField_ShorterArrayToARefStruct_FieldHoldsItAndTheFormerArrayKeepsItsElements(int length)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var former = Enumerable.Repeat(1, length).ToArray();
            var pair = new HeldArrayPair { Items = former, Other = [3] };
            int[] other = [9];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldKernel(ref pair, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
            var changed = former
                .Select(static (value, index) => (value, index))
                .Where(static e => e.value != 1)
                .ToArray();
            Assert.True(changed.Length == 0,
                $"{path.Name}: {changed.Length} elements of the former array changed, first " +
                string.Join(", ", changed.Take(8).Select(static e => $"[{e.index}]={e.value}")));
            Assert.Equal([9], other);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void WriteThenAssignField_BothArraysWritten_EachKeepsItsWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1];
            var pair = new HeldArrayPair { Items = former, Other = [3] };
            int[] other = [9, 9, 9];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchWriteThenAssignFieldKernel(ref pair, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
            Assert.Equal([7, 1], former);
            Assert.Equal([8, 9, 9], other);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SwapFields_ThenWriteBoth_FieldsSwappedAndWritesKept()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] first = [1, 2];
            int[] second = [5];
            var pair = new HeldArrayPair { Items = first, Other = second };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchSwapFieldsKernel(ref pair, blockDimX: 1));
            Assert.True(ReferenceEquals(second, pair.Items), $"{path.Name}: pair.Items is not the former Other");
            Assert.True(ReferenceEquals(first, pair.Other), $"{path.Name}: pair.Other is not the former Items");
            Assert.Equal([15], second);
            Assert.Equal([21, 2], first);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignFieldFromStruct_ArrayOfAnotherStructArgument_FieldHoldsIt()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            var source = new HeldArrayPair { Items = [3], Other = [4, 5] };
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignFieldFromStructKernel(ref pair, source, blockDimX: 1));
            Assert.True(ReferenceEquals(source.Other, pair.Items), $"{path.Name}: pair.Items is not source.Other");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignNestedField_StructInARefStruct_FieldHoldsTheArgument()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1, 1];
            var outer = new HeldArrayOuter
            {
                Floats = [0.5f],
                Inner = new HeldArrayPair { Items = former, Other = [2] }
            };
            int[] other = [9];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignNestedFieldKernel(ref outer, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, outer.Inner.Items), $"{path.Name}: outer.Inner.Items is not other");
            Assert.Equal([1, 1, 1], former);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignElementField_ElementOfAnArrayArgument_CallerSeesTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1, 1];
            int[] second = [2];
            HeldArrayPair[] pairs =
            [
                new() { Items = former, Other = [3] },
                new() { Items = second, Other = [4] }
            ];
            int[] other = [9];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignElementFieldKernel(pairs, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, pairs[0].Items), $"{path.Name}: pairs[0].Items is not other");
            Assert.True(ReferenceEquals(second, pairs[1].Items), $"{path.Name}: pairs[1].Items changed");
            Assert.Equal([1, 1, 1], former);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignConvertedField_ArrayOfStructsField_FieldHoldsTheArgumentAndTheFormerElementsKeepTheirWrites()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] held = [1, 1];
            HeldArrayPair[] former = [new() { Items = held, Other = [2] }];
            var list = new HeldPairList { Pairs = former };
            HeldArrayPair[] other = [new() { Items = [3], Other = [4] }, new() { Items = [5], Other = [6] }];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignConvertedFieldKernel(ref list, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, list.Pairs), $"{path.Name}: list.Pairs is not other");
            Assert.True(ReferenceEquals(held, former[0].Items), $"{path.Name}: former[0].Items changed");
            Assert.Equal([5, 1], held);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignByValueField_StructPassedByValue_CallerKeepsItsField()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1];
            var pair = new HeldArrayPair { Items = former, Other = [2] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignByValueFieldKernel(pair, other, o, blockDimX: 1));
            Assert.True(ReferenceEquals(former, pair.Items), $"{path.Name}: the caller's pair.Items changed");
            Assert.Equal([1], former);
            Assert.Equal(9, o[0]);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignFieldReadItems_CallerPassesTheField_ItemsReadsTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1];
            var pair = new HeldArrayPair { Items = former, Other = [2] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldReadItemsKernel(ref pair,
                ref pair.Items, other, o, blockDimX: 1));
            Assert.Equal(9, o[0]);
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
            Assert.Equal([1], former);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignItemsReadField_CallerPassesTheField_FieldReadsTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignItemsReadFieldKernel(ref pair,
                ref pair.Items, other, o, blockDimX: 1));
            Assert.Equal(9, o[0]);
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignNestedFieldReadItems_CallerPassesTheNestedField_ItemsReadsTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var outer = new HeldArrayOuter
            {
                Floats = [0.5f],
                Inner = new HeldArrayPair { Items = [1], Other = [2] }
            };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignNestedFieldReadItemsKernel(ref outer,
                ref outer.Inner.Items, other, o, blockDimX: 1));
            Assert.Equal(9, o[0]);
            Assert.True(ReferenceEquals(other, outer.Inner.Items), $"{path.Name}: outer.Inner.Items is not other");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignFieldReadItems_ItemsIsAnotherVariable_ItemsKeepsItsArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            int[] items = [4];
            var formerItems = items;
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldReadItemsKernel(ref pair, ref items,
                other, o, blockDimX: 1));
            Assert.Equal(4, o[0]);
            Assert.True(ReferenceEquals(formerItems, items), $"{path.Name}: items changed");
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignNullableHeld_ArrayOfANullableStruct_CallerGetsTheHeldArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] a = [1, 2, 3];
            HeldArrayPair? pair = new HeldArrayPair { Items = [4, 5], Other = [6] };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignNullableHeldKernel(ref a, pair, blockDimX: 1));
            Assert.True(ReferenceEquals(pair.Value.Items, a), $"{path.Name}: a is not pair.Value.Items");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignNullableField_ValueOfARefNullableStruct_FieldHoldsTheArgument()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1, 1];
            HeldArrayPair? pair = new HeldArrayPair { Items = former, Other = [2] };
            int[] other = [9];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignNullableFieldKernel(ref pair, other, blockDimX: 1));
            Assert.True(pair.HasValue, $"{path.Name}: pair has no value");
            Assert.True(ReferenceEquals(other, pair.Value.Items), $"{path.Name}: pair.Value.Items is not other");
            Assert.Equal([1, 1, 1], former);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignOneOfTwoHolders_OneArrayInBothFields_OtherFieldKeepsItAndBothWritesReachIt()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] shared = [1];
            var pair = new HeldArrayPair { Items = shared, Other = shared };
            int[] other = [9];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignOneOfTwoHoldersKernel(ref pair, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
            Assert.True(ReferenceEquals(shared, pair.Other), $"{path.Name}: pair.Other is not the shared array");
            Assert.Equal([7], shared);
            Assert.Equal([9], other);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignField_NullFieldGetsAnArray_FieldHoldsTheArgument()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = null!, Other = [2] }; // The field starts null, as C# allows
            int[] other = [9, 8];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldKernel(ref pair, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
        }
    }

    // CUDA gives every empty array one address, so there the field gets an empty array, not necessarily the argument
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignField_EmptyArgument_FieldHoldsItExceptForItsIdentityOnCuda()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1];
            var pair = new HeldArrayPair { Items = former, Other = [2] };
            var other = new int[0];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldKernel(ref pair, other, blockDimX: 1));
            if (path.Path == DiffPath.Cuda)
            {
                Assert.Empty(pair.Items);
            }
            else
            {
                Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
            }

            Assert.Equal([1, 1], former);
        }
    }

    // The array and a span over it are one memory, which the CPU converts as one group of elements
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignFieldThroughSpan_SpanOverTheArrayArgument_FieldsHoldTheAssignedArrays()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            int[] firstFormer = [1, 1, 1];
            int[] secondOther = [5, 6];
            HeldArrayPair[] pairs =
            [
                new() { Items = firstFormer, Other = [2] },
                new() { Items = [3], Other = secondOther }
            ];
            int[] other = [9];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldThroughSpanKernel(pairs,
                pairs.AsSpan(), other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, pairs[0].Items), $"{path.Name}: pairs[0].Items is not other");
            Assert.True(ReferenceEquals(secondOther, pairs[1].Items), $"{path.Name}: pairs[1].Items is not pairs[1].Other");
            Assert.Equal([1, 1, 1], firstFormer);
        }
    }

    // One variable for both struct parameters puts them in a group of overlapping arguments; its field is the slot of
    // items in the group's memory
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignFieldOfGroupReadItems_OneVariableForBothStructsAndItsField_ItemsReadsTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var o = new int[2];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldOfGroupReadItemsKernel(ref pair,
                ref pair, ref pair.Items, other, o, blockDimX: 1));
            Assert.Equal([9, 9], o);
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignThroughSecondTwin_OneArrayInTwoFields_ElementFieldHoldsTheArgument()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldArrayPair[] shared = [new() { Items = [1], Other = [2] }];
            var twins = new HeldPairTwins { Left = shared, Right = shared };
            int[] other = [9];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignThroughSecondTwinKernel(ref twins, other, blockDimX: 1));
            Assert.True(ReferenceEquals(other, shared[0].Items), $"{path.Name}: shared[0].Items is not other");
            Assert.True(ReferenceEquals(shared, twins.Left) && ReferenceEquals(shared, twins.Right),
                $"{path.Name}: a field lost the shared array");
        }
    }

    // The kernel's writes to an [In] argument never reach the caller, also through a field that took it. The native and
    // CUDA launchers only: the managed fallback hands the kernel's C# a copy of the [In] array, which the field then
    // holds (a separate gap of the managed fallback)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignInArgumentThroughTwin_InArrayWrittenThroughAField_FieldHoldsItAndItKeepsItsElements()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            HeldArrayPair[] shared = [new() { Items = [1], Other = [2] }];
            var twins = new HeldPairTwins { Left = shared, Right = shared };
            int[] source = [4, 4];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignInArgumentThroughTwinKernel(ref twins,
                source, blockDimX: 1));
            Assert.True(ReferenceEquals(source, shared[0].Items), $"{path.Name}: shared[0].Items is not source");
            Assert.Equal([4, 4], source);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OutAndRefOfOneField_CallerPassesTheFieldForBoth_ReadSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchOutAndRefOfOneFieldKernel(out holder.Items,
                ref holder.Items, ref holder, other, o, blockDimX: 1));
            Assert.True(o[0] == 9, $"{path.Name}: read saw {o[0]}");
            Assert.True(ReferenceEquals(other, holder.Items), $"{path.Name}: holder.Items is not other");
        }
    }

    // The out variable held another argument, or the struct's other field, before the call: that array still gets the
    // elements the kernel wrote into it, and the out variable gets the argument the kernel assigned
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void OutOverALaunchArray_OutVariableHeldAnotherArray_EachArrayGetsItsOwnWrite(bool heldTheField)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var w = heldTheField ? holder.Other : other;
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchOutOverALaunchArrayKernel(out w,
                ref holder.Items, ref holder, other, o, blockDimX: 1));
            Assert.True(ReferenceEquals(other, w), $"{path.Name}: w is not other");
            Assert.True(other[0] == 5, $"{path.Name}: other[0] is {other[0]}");
            Assert.True(holder.Other[0] == 6, $"{path.Name}: holder.Other[0] is {holder.Other[0]}");
            Assert.True(o[0] == 1, $"{path.Name}: read saw {o[0]}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignFieldFromRefParameter_RefArrayArgument_FieldHoldsIt()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            int[] a = [9, 8];
            var original = a;
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignFieldFromRefParameterKernel(ref pair, ref a, blockDimX: 1));
            Assert.True(ReferenceEquals(original, pair.Items), $"{path.Name}: pair.Items is not a");
            Assert.True(ReferenceEquals(original, a), $"{path.Name}: a changed");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AssignFieldFromInParameter_InArrayArgument_FieldHoldsIt()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            int[] a = [9, 8];
            path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignFieldFromInParameterKernel(ref pair, a, blockDimX: 1));
            Assert.True(ReferenceEquals(a, pair.Items), $"{path.Name}: pair.Items is not a");
        }
    }

    // The kernel's exception wins, and the assignment it made before it stopped reaches the caller, as in C#
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void AssignFieldThenStop_KernelThrows_KernelExceptionAndFieldAssigned()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var thrown = Record.Exception(() => path.Run(() =>
                StructHeldArrayDifferentialKernels.LaunchAssignFieldThenStopKernel(ref pair, other, 1, blockDimX: 1)));
            Assert.True(thrown is not null, $"{path.Name}: the failed launch did not throw");
            Assert.Contains("assigned, then stopped", thrown.Message, StringComparison.Ordinal);
            Assert.True(ReferenceEquals(other, pair.Items), $"{path.Name}: pair.Items is not other");
        }
    }

    // C# leaves the caller's variable alone until the kernel assigns the out parameter, so the field still holds its
    // array when the kernel reads it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void OutOnlyOfField_CallerPassesTheField_KernelReadsTheFormerArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchOutOnlyOfFieldKernel(ref holder, out holder.Items,
                other, o, blockDimX: 1));
            Assert.True(o[0] == 1, $"{path.Name}: the kernel read {o[0]}");
            Assert.True(ReferenceEquals(other, holder.Items), $"{path.Name}: holder.Items is not other");
        }
    }

    // The field's write-back changes the caller's variable of items before result is resolved; result is the array
    // items held when the kernel read it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ResultFromFieldThenAssign_FieldReassignedAfterTheRead_ResultIsTheFormerArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1];
            int[] other = [2];
            int[] result = [3];
            var holder = new HeldArrayPair { Items = former, Other = other };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchResultFromFieldThenAssignKernel(ref holder,
                ref holder.Items, ref result, blockDimX: 1));
            Assert.True(ReferenceEquals(former, result), $"{path.Name}: result is not the former array");
            Assert.True(ReferenceEquals(other, holder.Items), $"{path.Name}: holder.Items is not other");
        }
    }

    // The second of two fields that hold one array of converted elements walks the same elements again; the [In]
    // array the first walk put into an element keeps its elements. The managed fallback copies [In] arrays the struct
    // holds (a separate gap of the managed fallback)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignInLeavesThroughTwin_InConvertedArrayWrittenThroughAField_ItKeepsItsElements()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            HeldBag[] shared = [new() { Items = [new() { Tag = 5, Extra = [0] }] }];
            var twins = new HeldBagTwins { Left = shared, Right = shared };
            HeldLeaf[] source = [new() { Tag = 1, Extra = [0] }];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignInLeavesThroughTwinKernel(ref twins, source,
                blockDimX: 1));
            Assert.True(ReferenceEquals(source, shared[0].Items), $"{path.Name}: shared[0].Items is not source");
            Assert.True(source[0].Tag == 1, $"{path.Name}: source[0].Tag is {source[0].Tag}");
        }
    }

    // The launcher walks the argument's elements and the struct's field walks the same ones; the [In] array the first
    // walk put into an element keeps its elements (native paths, as above)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignInLeavesThroughArgumentAndField_InConvertedArrayWrittenThroughAField_ItKeepsItsElements()
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            HeldBag[] bags = [new() { Items = [new() { Tag = 5, Extra = [0] }] }];
            var holder = new HeldBagHolder { Bags = bags };
            HeldLeaf[] source = [new() { Tag = 1, Extra = [0] }];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignInLeavesThroughArgumentAndFieldKernel(
                ref holder, bags, source, blockDimX: 1));
            Assert.True(ReferenceEquals(source, bags[0].Items), $"{path.Name}: bags[0].Items is not source");
            Assert.True(source[0].Tag == 1, $"{path.Name}: source[0].Tag is {source[0].Tag}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReadAndWriteOfOneField_StructNeverWritten_ReadSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new HeldArrayPair { Items = [1], Other = [2] };
            int[] replacement = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReadAndWriteOfOneFieldKernel(ref holder.Items,
                ref holder.Items, ref holder, replacement, o, blockDimX: 1));
            Assert.True(o[0] == 9, $"{path.Name}: read saw {o[0]}");
            Assert.True(ReferenceEquals(replacement, holder.Items), $"{path.Name}: holder.Items is not replacement");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignFieldByMethod_CallerPassesTheField_ReadSeesTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new HeldMethodPair { Items = [1] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldByMethodKernel(ref holder,
                ref holder.Items, other, o, blockDimX: 1));
            Assert.True(o[0] == 9, $"{path.Name}: read saw {o[0]}");
            Assert.True(ReferenceEquals(other, holder.Items), $"{path.Name}: holder.Items is not other");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignFieldBySuppressedRef_CallerPassesTheField_ReadSeesTheAssignment()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var holder = new HeldArrayPair { Items = [1], Other = [2] };
            int[] other = [9];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignFieldBySuppressedRefKernel(ref holder,
                ref holder.Items, other, o, blockDimX: 1));
            Assert.True(o[0] == 9, $"{path.Name}: read saw {o[0]}");
            Assert.True(ReferenceEquals(other, holder.Items), $"{path.Name}: holder.Items is not other");
        }
    }

    // The struct by value is the kernel's copy: C# discards what the kernel assigns to its field, while the write
    // through it reaches the array it assigned (the launch resolves held arrays for the ref struct beside it). Its
    // int elements are written in place on the CPU, and a struct by value is not read back on CUDA, so this pins the
    // result on every path but not how a by-value struct is unmarshaled: the converted elements of
    // ReplaceBagItemsByValue and ReplaceConvertedItemsByValue do that
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignByValueFieldBesideRef_StructPassedByValue_CallerKeepsItsFieldAndTheWriteReachesTheOther()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1, 1];
            var pair = new HeldArrayPair { Items = former, Other = [2] };
            int[] target = [3, 3];
            var other = new HeldArrayPair { Items = [4], Other = target };
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignByValueFieldBesideRefKernel(pair,
                ref other, o, blockDimX: 1));
            Assert.True(ReferenceEquals(former, pair.Items), $"{path.Name}: the caller's pair.Items changed");
            Assert.Equal([1, 1, 1], former);
            Assert.True(ReferenceEquals(target, other.Other), $"{path.Name}: other.Other changed");
            Assert.Equal([7, 3], target);
            Assert.Equal(2, o[0]);
        }
    }

    // Converted elements without arrays: C# discards the assignment to the field of a struct by value, so the former
    // array keeps every element (not the assigned array's, nor what lies past a shorter one), and the write through
    // the field reaches the array the kernel assigned
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(4096, 1)]
    [InlineData(4, 4)]
    public void ReplaceConvertedItemsByValue_ArrayAssigned_FormerElementsKeepTheirValues(int length, int otherLength)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var former = Enumerable.Range(1, length).Select(static i => new ConvertedLeaf { Small = 1, Tag = i })
                .ToArray();
            var bag = new ConvertedBag { Items = former };
            var other = Enumerable.Range(0, otherLength).Select(static _ => new ConvertedLeaf { Small = 2, Tag = 9 })
                .ToArray();
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReplaceConvertedItemsByValueKernel(bag, other, o,
                blockDimX: 1));
            Assert.True(ReferenceEquals(former, bag.Items), $"{path.Name}: the caller's bag.Items changed");
            var changed = former
                .Select(static (leaf, index) => (leaf, index))
                .Where(static e => e.leaf.Tag != e.index + 1 || e.leaf.Small != 1)
                .ToArray();
            Assert.True(changed.Length == 0,
                $"{path.Name}: {changed.Length} elements of the former array changed, first " +
                string.Join(", ", changed.Take(8).Select(static e => $"[{e.index}]=({e.leaf.Small}, {e.leaf.Tag})")));
            Assert.True(other[0].Tag == 5, $"{path.Name}: other[0].Tag is {other[0].Tag}");
            Assert.Equal(otherLength, o[0]);
        }
    }

    // The ref parameter aliases the field the kernel assigns: the assigned array gets the element the kernel wrote
    // through it, and the former array keeps its elements
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void AssignBagItemsThroughAlias_CallerPassesTheField_FieldHoldsTheSourceWithItsWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] former = [new() { Tag = 3, Extra = [3] }];
            var holder = new HeldBag { Items = former };
            HeldLeaf[] source = [new() { Tag = 1, Extra = [1] }];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchAssignBagItemsThroughAliasKernel(ref holder,
                ref holder.Items, source, blockDimX: 1));
            Assert.True(ReferenceEquals(source, holder.Items), $"{path.Name}: holder.Items is not source");
            Assert.True(source[0].Tag == 9, $"{path.Name}: source[0].Tag is {source[0].Tag}");
            Assert.True(former[0].Tag == 3, $"{path.Name}: former[0].Tag is {former[0].Tag}");
        }
    }

    // A write through the alias before the assignment reaches the former array, and a write through the assigned
    // array after it reaches that array
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteItemsThenAssignField_CallerPassesTheField_EachArrayGetsItsOwnWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1];
            int[] source = [2];
            var holder = new HeldArrayPair { Items = former, Other = [3] };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchWriteItemsThenAssignFieldKernel(ref holder,
                ref holder.Items, source, blockDimX: 1));
            Assert.True(ReferenceEquals(source, holder.Items), $"{path.Name}: holder.Items is not source");
            Assert.True(former[0] == 9, $"{path.Name}: former[0] is {former[0]}");
            Assert.True(source[0] == 7, $"{path.Name}: source[0] is {source[0]}");
        }
    }

    // One array of converted elements in the struct's field and as an argument: the write through either reaches it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteTag_OneArrayInTheFieldAndAsArgument_CallerSeesTheWrite(bool throughField)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] shared = [new() { Tag = 1, Extra = [1] }];
            var bag = new HeldBag { Items = shared };
            path.Run(() =>
            {
                if (throughField)
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteFieldTagKernel(bag, shared, blockDimX: 1);
                }
                else
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteArgumentTagKernel(bag, shared, blockDimX: 1);
                }
            });
            Assert.True(shared[0].Tag == 7, $"{path.Name}: shared[0].Tag is {shared[0].Tag}");
        }
    }

    // The kernel writes an element of the held array, then clears the Nullable: the write reaches the caller's array
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ClearNullablePair_ElementWrittenFirst_ArrayKeepsTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] items = [1, 1];
            HeldArrayPair? pair = new HeldArrayPair { Items = items, Other = [2] };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchClearNullablePairKernel(ref pair, blockDimX: 1));
            Assert.False(pair.HasValue, $"{path.Name}: pair still has a value");
            Assert.True(items[0] == 5, $"{path.Name}: items[0] is {items[0]}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ClearNullableBag_ConvertedElementWrittenFirst_ArrayKeepsTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] leaves = [new() { Tag = 1, Extra = [1] }];
            HeldBag? bag = new HeldBag { Items = leaves };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchClearNullableBagKernel(ref bag, blockDimX: 1));
            Assert.False(bag.HasValue, $"{path.Name}: bag still has a value");
            Assert.True(leaves[0].Tag == 5, $"{path.Name}: leaves[0].Tag is {leaves[0].Tag}");
        }
    }

    // The kernel writes an element of the held array, then gives the Nullable a new value: the former array keeps the
    // write and the value holds the argument
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReplaceNullablePair_ElementWrittenFirst_FormerKeepsTheWriteAndValueHoldsTheSource()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] former = [1, 1];
            int[] source = [2];
            HeldArrayPair? pair = new HeldArrayPair { Items = former, Other = [3] };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReplaceNullablePairKernel(ref pair, source,
                blockDimX: 1));
            Assert.True(pair.HasValue && ReferenceEquals(source, pair.GetValueOrDefault().Items),
                $"{path.Name}: pair does not hold source");
            Assert.True(former[0] == 5, $"{path.Name}: former[0] is {former[0]}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReplaceNullableBag_ConvertedElementWrittenFirst_FormerKeepsTheWriteAndValueHoldsTheSource()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] former = [new() { Tag = 1, Extra = [1] }];
            HeldLeaf[] source = [new() { Tag = 2, Extra = [2] }];
            HeldBag? bag = new HeldBag { Items = former };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReplaceNullableBagKernel(ref bag, source,
                blockDimX: 1));
            Assert.True(bag.HasValue && ReferenceEquals(source, bag.GetValueOrDefault().Items),
                $"{path.Name}: bag does not hold source");
            Assert.True(former[0].Tag == 5, $"{path.Name}: former[0].Tag is {former[0].Tag}");
            Assert.True(source[0].Tag == 2, $"{path.Name}: source[0].Tag is {source[0].Tag}");
        }
    }

    // The Nullable had no value before the launch: the value the kernel gives it holds the argument with its write
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void GiveNullablePair_NoValueBefore_ValueHoldsTheSourceWithItsWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            int[] source = [2];
            HeldArrayPair? pair = null;
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchGiveNullablePairKernel(ref pair, source,
                blockDimX: 1));
            Assert.True(pair.HasValue && ReferenceEquals(source, pair.GetValueOrDefault().Items),
                $"{path.Name}: pair does not hold source");
            Assert.True(source[0] == 4, $"{path.Name}: source[0] is {source[0]}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void GiveNullableBag_NoValueBefore_ValueHoldsTheSourceWithItsWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] source = [new() { Tag = 2, Extra = [2] }];
            HeldBag? bag = null;
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchGiveNullableBagKernel(ref bag, source,
                blockDimX: 1));
            Assert.True(bag.HasValue && ReferenceEquals(source, bag.GetValueOrDefault().Items),
                $"{path.Name}: bag does not hold source");
            Assert.True(source[0].Tag == 4, $"{path.Name}: source[0].Tag is {source[0].Tag}");
        }
    }

    // One array of converted elements held by an element of an array of structs and passed as an argument: the write
    // through either reaches it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteTag_OneArrayInAnArrayOfStructsAndAsArgument_CallerSeesTheWrite(bool throughBags)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] shared = [new() { Tag = 1, Extra = [1] }];
            HeldBag[] bags = [new() { Items = shared }];
            path.Run(() =>
            {
                if (throughBags)
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteBagsTagKernel(bags, shared, blockDimX: 1);
                }
                else
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteArgumentTagBesideBagsKernel(bags, shared,
                        blockDimX: 1);
                }
            });
            Assert.True(shared[0].Tag == 7, $"{path.Name}: shared[0].Tag is {shared[0].Tag}");
        }
    }

    // One array of converted elements in the value of a ref Nullable struct and as two arguments: the two array
    // arguments share one shadow (the second takes the first's) and the Nullable value's field takes it as well; the
    // shared shadow is looked up inside the early record, beside the group membership test. With the current claim
    // order, which 1 and 2 (a write through an argument) fail without the early record; which 2 also fails when the
    // second argument does not take the first one's shadow, and which 1 when the first one's shadow is rented after
    // the second's. Which 0 (through the field) passes either way under this order; it stays because a claim order in
    // which the field's copy-back loses would make it the failing case
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void WriteTag_OneArrayInANullableAndAsTwoArguments_CallerSeesTheWrite(int which)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] shared = [new() { Tag = 1, Extra = [1] }];
            HeldBag? bag = new HeldBag { Items = shared };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchWriteTagBesideNullableAndTwoArraysKernel(ref bag,
                shared, shared, which, blockDimX: 1));
            Assert.True(shared[0].Tag == 7, $"{path.Name}: shared[0].Tag is {shared[0].Tag}");
        }
    }

    // One array of converted elements in the value of a ref Nullable struct and as an argument
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteTag_OneArrayInANullableAndAsArgument_CallerSeesTheWrite(bool throughNullable)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] shared = [new() { Tag = 1, Extra = [1] }];
            HeldBag? bag = new HeldBag { Items = shared };
            path.Run(() =>
            {
                if (throughNullable)
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteNullableTagKernel(ref bag, shared, blockDimX: 1);
                }
                else
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteArgumentTagBesideNullableKernel(ref bag, shared,
                        blockDimX: 1);
                }
            });
            Assert.True(shared[0].Tag == 7, $"{path.Name}: shared[0].Tag is {shared[0].Tag}");
        }
    }

    // Converted elements: the former array keeps its elements, which go back from its own shadow, and the write
    // through the field reaches the array the kernel assigned
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReplaceBagItemsByValue_ShorterArrayAssigned_FormerElementsKeepTheirValues()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] former = [new() { Tag = 1, Extra = [10] }, new() { Tag = 2, Extra = [20] }];
            var bag = new HeldBag { Items = former };
            HeldLeaf[] other = [new() { Tag = 3, Extra = [30] }];
            var o = new int[1];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReplaceBagItemsByValueKernel(bag, other, o,
                blockDimX: 1));
            Assert.True(ReferenceEquals(former, bag.Items), $"{path.Name}: the caller's bag.Items changed");
            Assert.True(former[0].Tag == 1 && former[1].Tag == 2,
                $"{path.Name}: former tags are {former[0].Tag}, {former[1].Tag}");
            Assert.True(other[0].Tag == 5, $"{path.Name}: other[0].Tag is {other[0].Tag}");
            Assert.Equal(1, o[0]);
        }
    }

    // Leaves whose Extra arrays the launch records, so that it records more arrays than a scan of its entries covers
    private static HeldLeaf[] ManyLeaves() =>
        Enumerable.Range(0, 9).Select(static i => new HeldLeaf { Tag = 1, Extra = [i] }).ToArray();

    // The out argument is null at the launch: the launch has many arrays, and the null one claims nothing
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PickHeldLeaves_OutArgumentBesideManyArrays_CallerGetsTheHeldArray()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bag = new HeldBag { Items = ManyLeaves() };
            HeldLeaf[] picked = [];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchPickHeldLeavesKernel(bag, out picked, blockDimX: 1));
            Assert.True(ReferenceEquals(bag.Items, picked), $"{path.Name}: picked is not bag.Items");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WriteBagsTag_NullArgumentBesideManyArrays_CallerSeesTheWrite()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldBag[] bags = [new() { Items = ManyLeaves() }];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchWriteBagsTagBesideOptionalKernel(bags, null,
                blockDimX: 1));
            Assert.True(bags[0].Items[0].Tag == 7, $"{path.Name}: bags[0].Items[0].Tag is {bags[0].Items[0].Tag}");
        }
    }

    // A struct among overlapping arguments (a group) holds the array argument: the write through either reaches it
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void WriteTag_HolderInAGroupOfSpanAndArray_CallerSeesTheWrite(int which)
    {
        foreach (var path in NativePaths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] shared = [new() { Tag = 1, Extra = [1] }];
            HeldBag[] bags = [new() { Items = shared }];
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchWriteTagThroughSpanOrArgumentKernel(bags,
                bags.AsSpan(), shared, which, blockDimX: 1));
            Assert.True(ReferenceEquals(bags[0].Items, shared), $"{path.Name}: bags[0].Items changed");
            Assert.True(shared[0].Tag == 7, $"{path.Name}: shared[0].Tag is {shared[0].Tag}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(1)]
    public void WriteTag_HolderPassedTwiceBesideItsField_CallerSeesTheWrite(int which)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            HeldLeaf[] shared = [new() { Tag = 1, Extra = [1] }];
            var bag = new HeldBag { Items = shared };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchWriteTagThroughTwinOrArgumentKernel(ref bag,
                ref bag, shared, which, blockDimX: 1));
            Assert.True(ReferenceEquals(bag.Items, shared), $"{path.Name}: bag.Items changed");
            Assert.True(shared[0].Tag == 7, $"{path.Name}: shared[0].Tag is {shared[0].Tag}");
        }
    }

    // An [Out] array of converted elements without arrays, which the struct also holds: the write through the
    // argument reaches the caller whichever of the two is unmarshaled first
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteOutConvertedTag_ArrayInTheFieldAndAsOutArgument_CallerSeesTheWrite(bool argumentFirst)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            ConvertedLeaf[] leaves = [new() { Small = 1, Tag = 1 }];
            var bag = new ConvertedBag { Items = leaves };
            path.Run(() =>
            {
                if (argumentFirst)
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteOutConvertedTagFirstKernel(leaves, ref bag,
                        blockDimX: 1);
                }
                else
                {
                    StructHeldArrayDifferentialKernels.LaunchWriteOutConvertedTagKernel(ref bag, leaves, blockDimX: 1);
                }
            });
            Assert.True(ReferenceEquals(bag.Items, leaves), $"{path.Name}: bag.Items changed");
            Assert.True(leaves[0].Tag == 7, $"{path.Name}: leaves[0].Tag is {leaves[0].Tag}");
        }
    }

    // Twelve or thirteen pairs pass 24 or 26 arrays: the launch looks every reassigned field up through the index by
    // address; with an odd count the middle field keeps its own array among them
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(12)]
    [InlineData(13)]
    public void ReverseItems_ManyPairs_EachFieldHoldsTheMirroredArrayWithItsWrite(int count)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pairs = Enumerable.Range(0, count).Select(static i => new HeldArrayPair { Items = [i * 10], Other = [i] })
                .ToArray();
            var items = pairs.Select(static p => p.Items).ToArray();
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReverseItemsKernel(pairs, blockDimX: 1));
            for (var i = 0; i < pairs.Length; i++)
            {
                var mirrored = items[pairs.Length - 1 - i];
                Assert.True(ReferenceEquals(mirrored, pairs[i].Items), $"{path.Name}: pairs[{i}].Items is not the mirrored array");
                Assert.True(mirrored[0] == (pairs.Length - 1 - i) * 10 + i,
                    $"{path.Name}: pairs[{i}].Items[0] is {mirrored[0]}");
            }
        }
    }

    // The same for arrays of converted elements, which the CPU passes as shadows
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(12)]
    [InlineData(13)]
    public void ReverseBagItems_ManyBags_EachFieldHoldsTheMirroredArrayWithItsWrite(int count)
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bags = Enumerable.Range(0, count).Select(static i => new HeldBag { Items = [new HeldLeaf { Tag = i, Extra = [i] }] })
                .ToArray();
            var items = bags.Select(static b => b.Items).ToArray();
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReverseBagItemsKernel(bags, blockDimX: 1));
            for (var i = 0; i < bags.Length; i++)
            {
                var mirrored = items[bags.Length - 1 - i];
                Assert.True(ReferenceEquals(mirrored, bags[i].Items), $"{path.Name}: bags[{i}].Items is not the mirrored array");
                Assert.True(mirrored[0].Tag == 100 + i, $"{path.Name}: bags[{i}].Items[0].Tag is {mirrored[0].Tag}");
            }
        }
    }

    // Twelve distinct empty arrays of converted elements: the CPU pins a shadow of its own for each, so each field
    // gets the mirrored array, as in C#. CUDA gives every empty array one device address (#2600), so no field looks
    // reassigned and each keeps its own array; this pins that wrong result, so that the fix for #2600 turns the CUDA
    // branch red and makes it assert the mirrored array as well
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReverseBagItems_ManyEmptyBags_EachFieldHoldsTheMirroredArrayExceptForItsIdentityOnCuda()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var bags = Enumerable.Range(0, 12).Select(static _ => new HeldBag { Items = new HeldLeaf[0] }).ToArray();
            var items = bags.Select(static b => b.Items).ToArray();
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchReverseBagItemsKernel(bags, blockDimX: 1));
            for (var i = 0; i < bags.Length; i++)
            {
                if (path.Path == DiffPath.Cuda)
                {
                    Assert.True(ReferenceEquals(items[i], bags[i].Items),
                        $"{path.Name}: bags[{i}].Items is not its own array (#2600 fixed? assert the mirrored array)");
                }
                else
                {
                    Assert.True(ReferenceEquals(items[bags.Length - 1 - i], bags[i].Items),
                        $"{path.Name}: bags[{i}].Items is not the mirrored array");
                }
            }
        }
    }

    // Two distinct empty arrays of converted elements swapped between two ref struct arguments. Only native checks
    // something here: it pins a shadow of its own for each empty array, so the swap is found by address; a shadow
    // shared between them (one empty array for both) would leave each field with its own array. Managed runs the C#
    // itself. CUDA gives both one device address (#2600) and leaves each field with its own array; this pins that
    // wrong result, so that the fix for #2600 turns the CUDA branch red and makes it assert the swap as well
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SwapBagItems_TwoEmptyArrays_FieldsSwapExceptForTheirIdentityOnCuda()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var a = new HeldLeaf[0];
            var b = new HeldLeaf[0];
            var first = new HeldBag { Items = a };
            var second = new HeldBag { Items = b };
            path.Run(() => StructHeldArrayDifferentialKernels.LaunchSwapBagItemsKernel(ref first, ref second,
                blockDimX: 1));
            if (path.Path == DiffPath.Cuda)
            {
                Assert.True(ReferenceEquals(a, first.Items) && ReferenceEquals(b, second.Items),
                    $"{path.Name}: the fields do not hold their own arrays (#2600 fixed? assert the swap)");
            }
            else
            {
                Assert.True(ReferenceEquals(b, first.Items) && ReferenceEquals(a, second.Items),
                    $"{path.Name}: the fields are not swapped");
            }
        }
    }
}
