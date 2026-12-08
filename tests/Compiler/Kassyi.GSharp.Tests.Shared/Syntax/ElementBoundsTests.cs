#nullable enable
using System;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An element of a stack array, of an <c>[InlineArray]</c> and of an <c>ArraySegment&lt;T&gt;</c> at an index outside
/// the array fails as in C# on the native CPU path, the managed path and the checked CUDA build, and reads and writes
/// the element at an index inside it. The release CUDA build does not check an index (semantics charter §3).
/// </summary>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class ElementBoundsTests : TranspilerTestBase
{
    // The index of the first element outside an array of three or four elements, and the far ones
    public static TheoryData<bool, int> OutOfRangeIndexes => new()
    {
        { false, -1 }, { true, -1 },
        { false, 3 }, { true, 3 },
        { false, 4 }, { true, 4 },
        { false, int.MinValue }, { true, int.MinValue },
        { false, int.MaxValue }, { true, int.MaxValue },
    };

    // The same for an array of four elements, for which 3 is inside
    public static TheoryData<bool, int> OutOfRangeIndexesOfFour => new()
    {
        { false, -1 }, { true, -1 },
        { false, 4 }, { true, 4 },
        { false, 5 }, { true, 5 },
        { false, int.MinValue }, { true, int.MinValue },
        { false, int.MaxValue }, { true, int.MaxValue },
    };

    // mutant: ElementBounds.TryGetCheckedLength returning false for a stack array leaves the read unchecked
    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_IndexInsideTheArray_ReadsAndStoresTheElement(bool forceManaged)
    {
        for (var index = 0; index < 3; index++)
        {
            int[] o = [-1];
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackSpanKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayWideIndexKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayInDeviceFunctionKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteStackArrayKernel(index, 5, o));
            Assert.Equal(5 * (int)Math.Pow(10, index), o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundStackArrayKernel(index, o));
            Assert.Equal(321 + (10 * (int)Math.Pow(10, index)), o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementStackArrayKernel(index, o));
            Assert.Equal(321 + (int)Math.Pow(10, index), o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchRefStackArrayKernel(index, o));
            Assert.Equal(321 + ((8 - index) * (int)Math.Pow(10, index)), o[0]);
        }
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexes))]
    public void StackArray_IndexOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackSpanKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayWideIndexKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayInDeviceFunctionKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteStackArrayKernel(index, 5, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundStackArrayKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementStackArrayKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchRefStackArrayKernel(index, o)));
        Assert.Equal([-1], o);
    }

    // A long index: an index at 2^32 would wrap to element 0 if it were narrowed to int before the comparison
    // mutant: __gsharp_element_index comparing static_cast<unsigned int>(index) lets 1L << 32 read element 0
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false, 3L)]
    [InlineData(true, 3L)]
    [InlineData(false, 1L << 32)]
    [InlineData(true, 1L << 32)]
    [InlineData(false, (1L << 32) + 1)]
    [InlineData(true, (1L << 32) + 1)]
    [InlineData(false, 1L << 40)]
    [InlineData(true, 1L << 40)]
    [InlineData(false, long.MinValue)]
    [InlineData(true, long.MinValue)]
    public void StackArray_WideIndexOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged, long index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayWideIndexKernel(index, o)));
        Assert.Equal([-1], o);
    }

    // C# stores the value of the right side before it checks the element
    // mutant: __gsharp_element_index evaluated before the right side of the store runs Bump after the throw
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_StoreOutsideTheArray_EvaluatesTheRightSideFirst(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] side = [0];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteStackArrayAfterSideEffectKernel(3, side)));

        Assert.Equal([1], side);
    }

    [Scenario(TestScenario.Boundary)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_CountedLoopsInsideTheArray_StoreEveryElement(bool forceManaged)
    {
        int[] o = [-1];

        Run(forceManaged, () => ElementBoundsKernels.LaunchCountUpStackArrayKernel(o));
        Assert.Equal(11 + (12 * 100) + (13 * 10000), o[0]);

        Run(forceManaged, () => ElementBoundsKernels.LaunchCountDownStackArrayKernel(o));
        Assert.Equal(11 + (2 * 100) + (13 * 10000), o[0]);
    }

    // The loop variable reaches the length, or the body moves it: the check stays
    // mutant: ElementBounds.IsAscendingWithin accepting <= with the bound at the length drops the check at index 3
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_LoopVariableLeavesTheArray_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCountUpToLengthStackArrayKernel(o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCountDownFromLengthStackArrayKernel(o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchLoopVariableWrittenStackArrayKernel(5, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchLoopVariableByRefStackArrayKernel(5, o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchLoopConditionStackArrayKernel(o)));
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchLoopOverLongerArrayStackArrayKernel(o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.Boundary)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_LoopVariableLeftAlone_StoresEveryElement(bool forceManaged)
    {
        int[] o = [-1];

        Run(forceManaged, () => ElementBoundsKernels.LaunchLoopVariableWrittenStackArrayKernel(0, o));
        Assert.Equal(3, o[0]);

        Run(forceManaged, () => ElementBoundsKernels.LaunchLoopVariableByRefStackArrayKernel(0, o));
        Assert.Equal(3, o[0]);
    }

    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void InlineArray_IndexInsideTheArray_ReadsAndStoresTheElement(bool forceManaged)
    {
        for (var index = 0; index < 4; index++)
        {
            int[] o = [-1];
            var place = (int)Math.Pow(10, index);

            Run(forceManaged, () => ElementBoundsKernels.LaunchReadInlineArrayKernel(index, o));
            Assert.Equal((index + 1) * 10, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchFieldInlineArrayKernel(index, o));
            Assert.Equal(index + 1, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteInlineArrayKernel(index, 4, o));
            Assert.Equal(4 * place, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundInlineArrayKernel(index, o));
            Assert.Equal(5 * place, o[0]);

            Run(forceManaged, () => ElementBoundsKernels.LaunchRefInlineArrayKernel(index, o));
            Assert.Equal(7 * place, o[0]);
        }

        int[] sum = [-1];
        Run(forceManaged, () => ElementBoundsKernels.LaunchCountUpInlineArrayKernel(sum));
        Assert.Equal(4321, sum[0]);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexesOfFour))]
    public void InlineArray_IndexOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadInlineArrayKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchFieldInlineArrayKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteInlineArrayKernel(index, 4, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundInlineArrayKernel(index, o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchRefInlineArrayKernel(index, o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void InlineArray_StoreOutsideTheArrayOrLoopPastTheLength_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] side = [0];
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteInlineArrayAfterSideEffectKernel(4, side)));
        Assert.Equal([0], side);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchWriteStackallocSpanAfterSideEffectKernel(3, side)));
        Assert.Equal([0], side);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCountUpToLengthInlineArrayKernel(o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.HappyPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_IndexInsideTheSegment_ReadsAndStoresTheElementAtTheOffset(bool forceManaged)
    {
        int[] backing = [1, 2, 3, 4, 5];
        var segment = new ArraySegment<int>(backing, 1, 3);
        int[] o = [-1];

        for (var index = 0; index < 3; index++)
        {
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentKernel(segment, index, o));
            Assert.Equal(backing[1 + index], o[0]);
        }

        Run(forceManaged, () => ElementBoundsKernels.LaunchWriteSegmentKernel(segment, 2, 90));
        Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundSegmentKernel(segment, 0, 100));
        Assert.Equal([1, 102, 3, 90, 5], backing);
    }

    // C# fails for any index of a default segment and of an empty one, at the end of an array as well
    // mutant: __gsharp_segment_at comparing with the length of the backing array lets the segment read past its count
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false, -1, 0)]
    [InlineData(true, -1, 0)]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(false, 3, 0)]
    [InlineData(true, 3, 0)]
    [InlineData(false, int.MinValue, 0)]
    [InlineData(true, int.MinValue, 0)]
    [InlineData(false, -1, 1)]
    [InlineData(true, -1, 1)]
    [InlineData(false, 3, 1)]
    [InlineData(true, 3, 1)]
    [InlineData(false, 4, 1)]
    [InlineData(true, 4, 1)]
    [InlineData(false, int.MaxValue, 1)]
    [InlineData(true, int.MaxValue, 1)]
    public void ArraySegment_IndexOutsideTheSegment_ThrowsArgumentOutOfRange(bool forceManaged, int index, int shape)
    {
        SkipOnReleaseCuda();
        int[] backing = [1, 2, 3, 4, 5];
        int[] o = [-1];

        // shape 0: no elements (the default one, an empty one, an empty one at the end of the array); shape 1: three of five
        ArraySegment<int>[] segments = shape == 0
            ? [default, new ArraySegment<int>([]), new ArraySegment<int>(backing, 5, 0)]
            : [new ArraySegment<int>(backing, 1, 3)];

        foreach (var segment in segments)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentKernel(segment, index, o)));
            Assert.Equal([-1], o);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchWriteSegmentKernel(segment, index, 99)));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundSegmentKernel(segment, index, 99)));
            Assert.Equal([1, 2, 3, 4, 5], backing);
        }
    }

    // The index expression runs before the check of the segment, as the arguments of the indexer do
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_DefaultSegmentWithAnIndexThatHasAnEffect_RunsTheEffectBeforeTheFailure(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] side = [0];
        int[] o = [-1];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentAfterSideEffectKernel(default, side, o)));

        Assert.Equal([1], side);
    }

    // C# takes the address of the element before it evaluates the right side of a compound assignment or the next
    // argument, so a failing index leaves the effect of the right side undone
    // mutant: __gsharp_element_index placed after the right side runs Bump before the failure
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_CompoundOrRefArgumentOutsideTheArray_FailsBeforeTheRightSideRuns(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] side = [0];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCompoundStackArrayAfterSideEffectKernel(3, side)));
        Assert.Equal([0], side);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchRefStackArrayAfterSideEffectKernel(3, side)));
        Assert.Equal([0], side);
    }

    // The right side runs before the check, and changes the variable that was the index; the store uses the old index
    // mutant: __gsharp_element_index left out of the element of a sequenced store (AppendElementOfTemps)
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_StoreWhoseRightSideChangesTheIndex_UsesTheOldIndex(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Run(forceManaged, () => ElementBoundsKernels.LaunchStoreAfterTheIndexChangedKernel(1, o));
        Assert.Equal(50, o[0]);

        o[0] = -1;
        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchStoreAfterTheIndexChangedKernel(3, o)));
        Assert.Equal([-1], o);
    }

    // The bound of the loop is computed in int, as C# does: it wraps around, so the loop leaves the array
    // mutant: TryGetBound computing the bound in BigInteger without the range of int
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_LoopBoundThatWrapsAroundInInt_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadUpToAWrappedBoundKernel(o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadDownFromAWrappedStartKernel(o)));
        Assert.Equal([-1], o);
    }

    // mutant: WritesLocal not seeing the receiver of a this ref extension method as a write
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_LoopVariableChangedByAThisRefExtension_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadAfterAThisRefExtensionKernel(o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [MemberData(nameof(OutOfRangeIndexes))]
    public void StackArray_ConditionalAccessOutsideTheArray_ThrowsIndexOutOfRange(bool forceManaged, int index)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadStackArrayConditionallyKernel(index, o)));
        Assert.Equal([-1], o);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_StoreWhoseRightSideChangesTheIndex_UsesTheOldIndexAndChecksIt(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] backing = [1, 2, 3, 4, 5];
        int[] o = [-1];

        Run(forceManaged, () => ElementBoundsKernels.LaunchStoreIntoSegmentAfterTheIndexChangedKernel(
            new ArraySegment<int>(backing, 1, 3), 1, o));
        Assert.Equal([1, 2, 5, 4, 5], backing);
        Assert.Equal([0], o);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchStoreIntoSegmentAfterTheIndexChangedKernel(
                new ArraySegment<int>(backing, 1, 3), 3, o)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchStoreIntoSegmentAfterTheIndexChangedKernel(
                default, 0, o)));
        Assert.Equal([1, 2, 5, 4, 5], backing);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_IncrementOutsideTheSegment_ThrowsArgumentOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] backing = [1, 2, 3, 4, 5];

        foreach (var segment in new[] { default, new ArraySegment<int>(backing, 5, 0), new ArraySegment<int>(backing, 1, 3) })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                Run(forceManaged, () => ElementBoundsKernels.LaunchIncrementSegmentKernel(segment, 3)));
        }

        Assert.Equal([1, 2, 3, 4, 5], backing);
    }

    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_SegmentChangedByTheIndexExpression_ChecksTheChangedSegment(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] backing = [1, 2, 3];
        int[] o = [-1];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentAfterTheIndexChangedItKernel(
                new ArraySegment<int>(backing), o)));
        Assert.Equal([-1], o);
    }

    // The message of the exception names the parameter of the indexer, also from a device function
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArraySegment_IndexOutsideTheSegmentInADeviceFunction_NamesTheIndexParameter(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchReadSegmentInDeviceFunctionKernel(default, 0, o)));

        Assert.Equal("index", exception.ParamName);
    }

    // The loop variable is changed by the other declarator of the header, so the loop is not proven to stay inside
    // mutant: scanning only the body of the loop for writes of the variable elides the check
    [Scenario(TestScenario.SadPath)]
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackArray_LoopVariableChangedByTheHeader_ThrowsIndexOutOfRange(bool forceManaged)
    {
        SkipOnReleaseCuda();
        int[] o = [-1];

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCountUpAfterTheHeaderChangedItKernel(o)));
        Assert.Equal([-1], o);

        Assert.Throws<IndexOutOfRangeException>(() =>
            Run(forceManaged, () => ElementBoundsKernels.LaunchCountDownAfterTheHeaderChangedItKernel(o)));
        Assert.Equal([-1], o);
    }

    // The release CUDA build does not check an index (semantics charter: it keeps three checks); the checked build
    // checks it as C# does
    private void SkipOnReleaseCuda() =>
        Skip.If(IsCudaDialect && !DiffPaths.IsCudaCheckedBuild,
            "The release CUDA build does not check the index; the checked build does and keeps the context usable.");

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
