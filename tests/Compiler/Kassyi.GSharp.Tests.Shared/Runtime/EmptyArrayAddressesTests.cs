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

    // Past the null partition the addresses lie in chunks: every address inside the chunk's allocation, one stride past its
    // base at the lowest, and never the base or the end of the chunk, which is where the next allocation starts
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(254)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(510)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(600)]
    public void AddressOf_PastThePartition_LieInsideTheirChunkAndNeverOnItsBase(int count)
    {
        var table = new ChunkedTable();
        var seen = new HashSet<nint>();
        for (var k = 1; k <= count; k++)
        {
            var address = table.AddressOf(new int[0], NoStream);
            Assert.True(seen.Add(address), $"object {k} repeats an address");
            Assert.Equal((nint)0, address % 256);
            if (k <= EmptyArrayAddresses.SyntheticAddresses)
            {
                continue;
            }

            var chunk = (k - EmptyArrayAddresses.SyntheticAddresses - 1) / EmptyArrayAddresses.AddressesPerChunk;
            var chunkBase = ChunkedTable.BaseOf(chunk);
            Assert.True(address >= chunkBase + 256 && address < chunkBase + EmptyArrayAddresses.ChunkAllocationBytes,
                $"object {k}: address {address:x} lies outside the chunk at {chunkBase:x}");
        }

        var expectedChunks = count <= EmptyArrayAddresses.SyntheticAddresses
            ? 0
            : (count - EmptyArrayAddresses.SyntheticAddresses - 1) / EmptyArrayAddresses.AddressesPerChunk + 1;
        Assert.Equal(expectedChunks, table.ChunkCount);

        table.Free(NoStream);
        Assert.Equal(expectedChunks, table.FreedChunks.Count);
        Assert.Equal(0, table.ChunkCount);
    }

    // The array behind an address is found again for every kind of address: below the partition, in a chunk, from the
    // linear scan and from the dictionary; a view, a span, an address of nothing and a freed table give none
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void OwnerAt_AddressOfEveryObject_IsTheObjectItWasGivenFor()
    {
        var table = new ChunkedTable();
        var arrays = new int[600][];
        var addresses = new nint[arrays.Length];
        for (var i = 0; i < arrays.Length; i++)
        {
            arrays[i] = new int[0];
            addresses[i] = table.AddressOf(arrays[i], NoStream);
        }

        for (var i = 0; i < arrays.Length; i++)
        {
            Assert.Same(arrays[i], table.OwnerAt(addresses[i]));
        }

        int[] longer = [1, 2, 3];
        Assert.Null(table.OwnerAt(table.ViewAddressOf<int>(longer.AsMemory(1, 0), NoStream)));
        Assert.Null(table.OwnerAt(table.NewAddress(NoStream)));
        Assert.Null(table.OwnerAt(0));
        Assert.Null(table.OwnerAt(GSharpArrayProxy.EmptyArrayData));
        Assert.Null(table.OwnerAt(GSharpArrayProxy.UnassignedArrayData));
        Assert.Null(table.OwnerAt(addresses[0] + 8));
        Assert.Null(table.OwnerAt(ChunkedTable.BaseOf(0)));
        Assert.Null(table.OwnerAt(ChunkedTable.BaseOf(0) + EmptyArrayAddresses.ChunkAllocationBytes));
        Assert.Null(table.OwnerAt(ChunkedTable.BaseOf(5) + 256));

        table.Free(NoStream);
        Assert.Null(table.OwnerAt(addresses[0]));
        Assert.Null(table.OwnerAt(addresses[599]));
    }

    // A table whose chunks are fake allocations, one right after the other, as the stream-ordered pool places them
    private sealed class ChunkedTable : EmptyArrayAddresses
    {
        private const long Start = 0x2_0000_0000L;
        private int _next;

        public List<IntPtr> FreedChunks { get; } = [];

        public static nint BaseOf(int chunk) => (nint)(Start + (long)chunk * ChunkAllocationBytes);

        internal override IntPtr AllocateChunk(IntPtr hStream) => BaseOf(_next++);

        internal override bool FreeChunk(IntPtr chunk, IntPtr hStream)
        {
            FreedChunks.Add(chunk);
            return true;
        }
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
