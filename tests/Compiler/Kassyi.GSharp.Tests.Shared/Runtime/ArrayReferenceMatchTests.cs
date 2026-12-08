using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// The addresses that a CUDA launch gives the empty arguments and the unassigned slot of an <c>out</c> array, and how
/// <see cref="ArrayReferenceMatch"/> and the take methods of the error channels use them.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class ArrayReferenceMatchTests
{
    // A device address, never dereferenced here
    private static readonly nint ArrayBase = (nint)0x7000_0000_1000L;

    // The address that a launch gives its (index + 1)-th distinct empty array (EmptyArrayAddresses)
    private static nint EmptyAt(int index) => EmptyArrayAddresses.SyntheticAddressAt(index + 1);

    // An empty value matches the empty argument it has the address of, and no other; a value lying within no argument
    // matches none, whatever the element size
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(4)]
    [InlineData(24)]
    public void OffsetIn_EmptyValueAndEmptyArguments_MatchesOnlyTheOneAtItsAddress(int elementSize)
    {
        for (var value = 0; value < 8; value++)
        {
            var proxy = new GSharpArrayProxy(EmptyAt(value), 0);
            for (var argument = 0; argument < 8; argument++)
            {
                var offset = ArrayReferenceMatch.OffsetIn(proxy, EmptyAt(argument), 0, elementSize);
                Assert.Equal(value == argument ? 0 : -1, offset);
            }
        }
    }

    // The plain empty address belongs to a Marshal_ call without a launch: no empty array of a launch has it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OffsetIn_PlainEmptyAddress_MatchesNoParameterAddress()
    {
        var held = new GSharpArrayProxy(GSharpArrayProxy.EmptyArrayData, 0);

        for (var argument = 0; argument < 8; argument++)
        {
            Assert.Equal(-1, ArrayReferenceMatch.OffsetIn(held, EmptyAt(argument), 0, 4));
        }

        Assert.Equal(0, ArrayReferenceMatch.OffsetIn(held, GSharpArrayProxy.EmptyArrayData, 0, 4));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OffsetIn_UnassignedMarker_MatchesNoArgument()
    {
        var marker = new GSharpArrayProxy(GSharpArrayProxy.UnassignedArrayData, 0);

        Assert.Equal(-1, ArrayReferenceMatch.OffsetIn(marker, EmptyAt(0), 0, 4));
        Assert.Equal(-1, ArrayReferenceMatch.OffsetIn(marker, EmptyAt(3), 0, 4));
        Assert.Equal(-1, ArrayReferenceMatch.OffsetIn(marker, ArrayBase, 16, 4));
    }

    // A slice of length 0 at the end of an array lies within it, at the offset of its length
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OffsetIn_EmptySliceAtTheEndOfAnArray_IsAtTheLength()
    {
        var tail = new GSharpArrayProxy(ArrayBase + 16, 0);

        Assert.Equal(4, ArrayReferenceMatch.OffsetIn(tail, ArrayBase, 4, 4));
        Assert.Equal(-1, ArrayReferenceMatch.OffsetIn(tail, ArrayBase, 3, 4));
    }

    // A slot that holds a negative length (a slot that no thread wrote completely) lies within no argument
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void OffsetIn_NegativeLength_MatchesNoArgument()
    {
        var torn = new GSharpArrayProxy { Data = ArrayBase + 4, Length = -2 };

        Assert.Equal(-1, ArrayReferenceMatch.OffsetIn(torn, ArrayBase, 8, 4));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void OutNotAssigned_NamesTheKernelAndTheParameter()
    {
        var error = ArrayReferenceMatch.OutNotAssigned("Kernels.PickKernel", "dst");

        Assert.Contains("'Kernels.PickKernel'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'dst'", error.Message, StringComparison.Ordinal);
    }

    // With no error recorded, the launcher that takes the error gets nothing to throw, and the one that throws throws
    // nothing; epoch 0 is the epoch of a launch that owns no record
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void TakeLaunchError_NoErrorRecorded_ReturnsNullAndThrowIfLaunchErrorThrowsNothing()
    {
        Assert.Null(LaunchErrorRecords.TakeLaunchError(0u));
        LaunchErrorRecords.ThrowIfLaunchError(0u);
        Assert.Null(DeviceErrorSlot.TakeDeviceError());
    }
}
