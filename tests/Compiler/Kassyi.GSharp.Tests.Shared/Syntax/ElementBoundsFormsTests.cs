#nullable enable
using System;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// The element forms (<c>out</c>, <c>in</c>, <c>++</c>, an index with an effect, a nested element, a device function),
/// the index types and the mask of an index of a stack array and an <c>[InlineArray]</c>, and the elements read after a
/// barrier, where the body runs in the state machine and its locals live in the context.
/// </summary>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ElementBoundsFormsTests : ElementBoundsTestBase
{
    public static TheoryData<bool, int> OutOfRangeIndexes => new()
    {
        { false, -1 }, { true, -1 },
        { false, 3 }, { true, 3 },
        { false, 4 }, { true, 4 },
        { false, int.MinValue }, { true, int.MinValue },
        { false, int.MaxValue }, { true, int.MaxValue },
    };

    public static TheoryData<bool, int> OutOfRangeIndexesOfFour => new()
    {
        { false, -1 }, { true, -1 },
        { false, 4 }, { true, 4 },
        { false, 5 }, { true, 5 },
        { false, int.MinValue }, { true, int.MinValue },
        { false, int.MaxValue }, { true, int.MaxValue },
    };

    // --- After a barrier ---

    // mutant: ElementBounds treating a node whose operation is missing as no element leaves the access unchecked
    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ElementAfterABarrier_IndexInsideTheArray_ReadsAndStoresTheElement(bool forceManaged)
    {
        for (var index = 0; index < 3; index++)
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayAfterBarrierKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteStackArrayAfterBarrierKernel(index, 5, o));
            Assert.Equal(5 * (int)Math.Pow(10, index), o[0]);
        }

        for (var index = 0; index < 4; index++)
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadInlineArrayAfterBarrierKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);
        }

        int[] sum = [-1];
        Run(forceManaged, () => ElementBoundsKernels.LaunchCountUpStackArrayAfterBarrierKernel(sum));
        Assert.Equal(10, sum[0]);

        int[] backing = [1, 2, 3, 4, 5];
        for (var index = 0; index < 3; index++)
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentAfterBarrierKernel(
                new ArraySegment<int>(backing, 1, 3), index, o));
            Assert.Equal(backing[1 + index], o[0]);
        }
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexes))]
    public void ElementAfterABarrier_StackArrayIndexOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayAfterBarrierKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteStackArrayAfterBarrierKernel(index, 5, o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexesOfFour))]
    public void ElementAfterABarrier_InlineArrayIndexOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadInlineArrayAfterBarrierKernel(index, o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexes))]
    public void ElementAfterABarrier_SegmentIndexOutsideTheSegment_ThrowsArgumentOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] backing = [1, 2, 3, 4, 5];
        int[] o = [-1];

        foreach (var segment in new[] { default, new ArraySegment<int>(backing, 1, 3) })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentAfterBarrierKernel(segment, index, o)));
            Assert.Equal([-1], o);
        }
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public void ElementAfterABarrier_DefaultSegmentAnyIndex_ThrowsArgumentOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentAfterBarrierKernel(default, index, o)));
        Assert.Equal([-1], o);
    }

    // --- An ArraySegment<T> with a right side that has an effect ---

    // C# calls set_Item(0, CountCall(side)): CountCall runs, then the indexer fails. A compound assignment calls get_Item first,
    // which fails before CountCall runs
    // mutant: the compound assignment of a segment spilled after the right side runs CountCall before the failure
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_DefaultSegmentStoreAndCompoundWithAnEffect_FollowTheOrderOfCSharp(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] side = [0];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteSegmentAfterSideEffectKernel(default, side)));
        Assert.Equal([1], side);

        side[0] = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundSegmentAfterSideEffectKernel(default, side)));
        Assert.Equal([0], side);
    }

    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_StoreAndCompoundWithAnEffectInsideTheSegment_RunTheEffectOnce(bool forceManaged)
    {
        int[] backing = [1, 2, 3, 4, 5];
        int[] side = [0];

        Run(forceManaged, () => ElementBoundsKernels.LaunchWriteSegmentAfterSideEffectKernel(
            new ArraySegment<int>(backing, 1, 3), side));
        Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundSegmentAfterSideEffectKernel(
            new ArraySegment<int>(backing, 1, 3), side));

        Assert.Equal([1, 154, 3, 4, 5], backing);
        Assert.Equal([2], side);
    }

    // --- The forms of an element ---

    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_ElementForms_ReadAndStoreTheElement(bool forceManaged)
    {
        for (var index = 0; index < 3; index++)
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchOutStackArrayKernel(index, o));
            Assert.Equal(5 * (int)Math.Pow(10, index), o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchInStackArrayKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchInWithoutKeywordStackArrayKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            // s[k++] += 1 moves k by one and the element by one
            var expected = 10 + (20 * 100) + (30 * 10000);
            expected += (int)Math.Pow(100, index);
            expected += (index + 1) * 1000000;
            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundWithIndexEffectKernel(index, o));
            Assert.Equal(expected, o[0]);

            int[] side = [0];
            Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementWithIndexEffectKernel(index, side, o));
            Assert.Equal(321 + (int)Math.Pow(10, index), o[0]);
            Assert.Equal([1], side);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadCollectionExpressionStackArrayKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);
        }
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexes))]
    public void StackArray_ElementFormsOutsideTheArray_ThrowIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchOutStackArrayKernel(index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchInStackArrayKernel(index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchInWithoutKeywordStackArrayKernel(index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundWithIndexEffectKernel(index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadCollectionExpressionStackArrayKernel(index, o)));
        Assert.Equal([-1], o);

        // The index runs once, before the check
        int[] side = [0];
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementWithIndexEffectKernel(index, side, o)));
        Assert.Equal([1], side);
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void InlineArray_ElementForms_ReadAndStoreTheElement(bool forceManaged)
    {
        for (var index = 0; index < 4; index++)
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementInlineArrayKernel(index, o));
            Assert.Equal((int)Math.Pow(10, index), o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadInlineArrayInDeviceFunctionKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);
        }

        for (var row = 0; row < 2; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                int[] o = [-1];
                Run(forceManaged, () => ElementBoundsKernels.LaunchNestedInlineArrayKernel(row, column, o));
                Assert.Equal((row * 10) + column, o[0]);
            }
        }
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexesOfFour))]
    public void InlineArray_ElementFormsOutsideTheArray_ThrowIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementInlineArrayKernel(index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadInlineArrayInDeviceFunctionKernel(index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchNestedInlineArrayKernel(0, index, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchNestedInlineArrayKernel(index, 0, o)));
        Assert.Equal([-1], o);
    }

    // The outer index is outside the two rows, and the inner one outside the four columns
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false, 2, 0)]
    [InlineData(true, 2, 0)]
    [InlineData(false, 1, 4)]
    [InlineData(true, 1, 4)]
    [InlineData(false, 0, -1)]
    [InlineData(true, 0, -1)]
    public void InlineArray_NestedElementOutsideTheRowOrTheColumn_ThrowsIndexOutOfRange(bool forceManaged, int row,
        int column)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchNestedInlineArrayKernel(row, column, o)));
        Assert.Equal([-1], o);
    }

    // The index is an element of another stack array: t[2] is 5, outside the three elements of s
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    public void StackArray_NestedElementOutsideEitherArray_ThrowsIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchNestedStackArrayKernel(index, o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_NestedElementInsideBothArrays_ReadsTheElement(bool forceManaged)
    {
        int[] o = [-1];

        Run(forceManaged, () => ElementBoundsKernels.LaunchNestedStackArrayKernel(0, o));
        Assert.Equal(30, o[0]);

        Run(forceManaged, () => ElementBoundsKernels.LaunchNestedStackArrayKernel(1, o));
        Assert.Equal(20, o[0]);
    }

    // --- The index types ---

    [Scenario(TestScenario.Boundary)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_IndexOfEveryIntegerType_ReadsTheElement(bool forceManaged)
    {
        for (var index = 0; index < 3; index++)
        {
            int[] o = [-1];
            var expected = (index + 1) * 10;

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByUIntKernel((uint)index, o));
            Assert.Equal(expected, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByULongKernel((ulong)index, o));
            Assert.Equal(expected, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayBySByteKernel((sbyte)index, o));
            Assert.Equal(expected, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByCharKernel((char)index, o));
            Assert.Equal(expected, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByNIntKernel(index, o));
            Assert.Equal(expected, o[0]);
        }

        int[] slot = [-1];
        Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayBySlotKernel(ElementBoundsSlot.First, slot));
        Assert.Equal(10, slot[0]);
        Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayBySlotKernel(ElementBoundsSlot.Third, slot));
        Assert.Equal(30, slot[0]);
    }

    // mutant: __gsharp_element_index comparing static_cast<int>(index) lets uint.MaxValue (-1) fail as a negative one
    // and 2^32 + 1 read element 1
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_IndexOfAnIntegerTypeOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        foreach (var index in new uint[] { 3, int.MaxValue, (uint)int.MaxValue + 1, uint.MaxValue })
        {
            Assert.Throws<IndexOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByUIntKernel(index, o)));
        }

        foreach (var index in new ulong[] { 3, uint.MaxValue, (ulong)uint.MaxValue + 1, (ulong)uint.MaxValue + 2, 1UL << 40, long.MaxValue })
        {
            Assert.Throws<IndexOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByULongKernel(index, o)));
        }

        foreach (var index in new sbyte[] { -1, 3, sbyte.MinValue, sbyte.MaxValue })
        {
            Assert.Throws<IndexOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayBySByteKernel(index, o)));
        }

        foreach (var index in new[] { 'a', (char)3, char.MaxValue })
        {
            Assert.Throws<IndexOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByCharKernel(index, o)));
        }

        foreach (var index in new long[] { -1, 3, 1L << 32, (1L << 32) + 1, long.MinValue, long.MaxValue })
        {
            Assert.Throws<IndexOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayByNIntKernel(index, o)));
        }

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayBySlotKernel(ElementBoundsSlot.Far, o)));
        Assert.Equal([-1], o);
    }

    // --- The mask of an index ---

    [Scenario(TestScenario.Boundary)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_IndexMaskedToTheLength_ReadsTheElementForAnyInt(bool forceManaged)
    {
        foreach (var index in new[] { -1, 0, 5, 8, 15, int.MinValue, int.MaxValue })
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadMaskedStackArrayKernel(index, o));
            Assert.Equal((index & 7) * 3, o[0]);
        }
    }

    // mutant: the range of a mask taken from the right operand alone accepts index & 8 for an array of eight elements
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_IndexMaskedPastTheLength_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Run(forceManaged, () => ElementBoundsKernels.LaunchReadWronglyMaskedStackArrayKernel(0, o));
        Assert.Equal(0, o[0]);

        o[0] = -1;
        foreach (var index in new[] { 8, -1, 15, int.MaxValue })
        {
            Assert.Throws<IndexOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadWronglyMaskedStackArrayKernel(index, o)));
        }

        Assert.Equal([-1], o);
    }
}
