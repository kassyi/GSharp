using System.Buffers;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Runtime.Interop;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// The addresses that one CUDA launch gives its empty arrays and views: one per object, different for different
/// objects, aligned, non-null, never the unassigned marker, and below the end of the null partition until it is full.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.CpuExecution)]
public sealed class EmptyArrayAddressesTests
{
    // No chunk is allocated below the partition's end, so the stream is never used
    private static readonly IntPtr NoStream = IntPtr.Zero;

    // Every address below the partition's end: distinct, a multiple of 256, at least one stride above the plain
    // address, below the limit, and never null, the plain address or the unassigned marker
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddressOf_EveryObjectBelowThePartitionEnd_HasAnAlignedAddressOfItsOwn()
    {
        var table = new EmptyArrayAddresses();
        var seen = new HashSet<nint>();
        for (var k = 1; k <= EmptyArrayAddresses.SyntheticAddresses; k++)
        {
            var address = table.AddressOf(new int[0], NoStream);
            Assert.True(seen.Add(address), $"object {k} repeats an address");
            Assert.Equal((nint)0, address % 256);
            Assert.InRange(address, GSharpArrayProxy.EmptyArrayData + GSharpArrayProxy.EmptyArrayDataStride,
                GSharpArrayProxy.EmptyArrayDataLimit - 1);
        }

        Assert.Equal(254, EmptyArrayAddresses.SyntheticAddresses);
        Assert.Equal((nint)512, EmptyArrayAddresses.SyntheticAddressAt(1));
        Assert.Equal((nint)65280, EmptyArrayAddresses.SyntheticAddressAt(254));
        Assert.Equal((nint)0, EmptyArrayAddresses.SyntheticAddressAt(255));
        Assert.DoesNotContain(GSharpArrayProxy.EmptyArrayData, seen);
        Assert.DoesNotContain(GSharpArrayProxy.UnassignedArrayData, seen);
        Assert.DoesNotContain((nint)0, seen);
        Assert.Equal(0, table.ChunkCount);
    }

    // The same object gets its address again past the linear scan (the dictionary), and so does every earlier one
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(40)]
    public void AddressOf_SameObjectAgain_GetsTheSameAddress(int count)
    {
        var table = new EmptyArrayAddresses();
        var arrays = new object[count];
        var addresses = new nint[count];
        for (var i = 0; i < count; i++)
        {
            arrays[i] = i % 2 == 0 ? new int[0] : new float[0];
            addresses[i] = table.AddressOf(arrays[i], NoStream);
        }

        for (var i = count - 1; i >= 0; i--)
        {
            Assert.Equal(addresses[i], table.AddressOf(arrays[i], NoStream));
        }

        Assert.Equal(count, table.Count);
        Assert.Equal(count, addresses.Distinct().Count());
    }

    // An empty view over an empty array is that array; over a longer array, one address per offset, apart from the
    // array; ImmutableArray and ArraySegment views of one empty array are that array as well
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ViewAddressOf_EmptyViews_FollowTheArrayAndOffsetAsCSharpCompares()
    {
        var table = new EmptyArrayAddresses();
        var empty = new int[0];
        int[] longer = [1, 2, 3, 4];

        var whole = table.AddressOf(empty, NoStream);
        Assert.Equal(whole, table.ViewAddressOf<int>(empty.AsMemory(), NoStream));
        Assert.Equal(whole, table.ViewAddressOf<int>(new ArraySegment<int>(empty).AsMemory(), NoStream));
        Assert.Equal(whole, table.ViewAddressOf<int>(ImmutableCollectionsMarshal.AsImmutableArray(empty).AsMemory(),
            NoStream));

        var atOne = table.ViewAddressOf<int>(longer.AsMemory(1, 0), NoStream);
        var atThree = table.ViewAddressOf<int>(longer.AsMemory(3, 0), NoStream);
        Assert.NotEqual(atOne, atThree);
        Assert.Equal(atOne, table.ViewAddressOf<int>(new ArraySegment<int>(longer, 1, 0).AsMemory(), NoStream));
        Assert.NotEqual(whole, atOne);
        Assert.Equal(3, table.Count);
    }

    // A view over native memory compares by its manager and start; a span names no array and gets a fresh address
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ViewAddressOf_ManagerAndNewAddress_KeepTheirOwnIdentity()
    {
        var table = new EmptyArrayAddresses();
        using var manager = new EmptyManager();

        var first = table.ViewAddressOf<int>(manager.Memory, NoStream);
        Assert.Equal(first, table.ViewAddressOf<int>(manager.Memory, NoStream));
        var fresh = table.NewAddress(NoStream);
        Assert.NotEqual(first, fresh);
        Assert.NotEqual(fresh, table.NewAddress(NoStream));
        Assert.Equal(3, table.Count);
    }

    // Free forgets the objects: the next launch numbers its empty arrays from the first address again
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Free_AfterALaunch_StartsTheNumberingAgain()
    {
        var table = new EmptyArrayAddresses();
        var a = new int[0];
        var first = table.AddressOf(a, NoStream);
        _ = table.AddressOf(new int[0], NoStream);

        table.Free(NoStream);

        Assert.Equal(0, table.Count);
        Assert.Equal(first, table.AddressOf(new int[0], NoStream));
        Assert.NotEqual(first, table.AddressOf(a, NoStream));
    }

    private sealed class EmptyManager : MemoryManager<int>
    {
        public override Span<int> GetSpan() => [];

        public override MemoryHandle Pin(int elementIndex = 0) => default;

        public override void Unpin()
        {
            // Nothing is pinned: the manager has no memory
        }

        protected override void Dispose(bool disposing)
        {
            // Nothing to release
        }
    }
}
