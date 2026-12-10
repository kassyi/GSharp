using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kassyi.GSharp.Core;

public static partial class ManagedGpuContext
{
    // The connection between the managed launch and the race detector of its block state (ManagedRaceDetector): the
    // launch starts and ends it, every block begins an epoch in it, the memory the launch makes (shared memory, the device
    // heap) is registered with it, and the entries of the generated code report to it. A detector is created when the
    // first launch of a block state starts and is kept for the launches after it.

    // The detector of the running launch of the calling thread's block state, or null outside a launch
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ManagedRaceDetector? GetActiveRace() => t_blockState is { Race: { Active: true } race } ? race : null;

    private static void BeginRaceLaunch(ManagedBlockState state, ReadOnlySpan<ManagedRaceRange> ranges)
    {
        var race = state.Race ??= new ManagedRaceDetector();
        race.BeginLaunch(ranges);
        state.RaceSharedStarts?.Clear();
        state.RaceBlockRun++;
    }

    private static void EndRaceLaunch(ManagedBlockState state)
    {
        if (state.Race is not { Active: true } race)
        {
            return;
        }

        // The numbers are read before the ranges go with the launch; the pool after it, which is what stays for the next one
        var tally = ManagedRaceTally.Current;
        var pages = tally is null ? 0 : race.PageCount;
        var extensions = tally is null ? 0 : race.ExtensionCount;
        race.EndLaunch();
        state.RaceSharedStarts?.Clear();
        tally?.RecordLaunchEnd(new ManagedRaceLaunchStats(race.OrderDependent, pages, extensions, race.PooledBytes));
    }

    // The block starts: nothing the detector remembers orders anything of it, and the shared memory of the block before
    // it is not the memory of this one. A block that resumes in a later grid phase has its shared memory back: the state
    // machine form declares it again on resume, the stack form does not run the declarations again, so the regions the
    // block declared in an earlier phase are registered here
    private static void BeginRaceBlock(int blockX, int blockY, int blockZ, int blockDimX, int blockDimY,
        int linearBlock)
    {
        if (t_blockState is not { Race: { Active: true } race } state)
        {
            return;
        }

        if (state.RaceSharedStarts is { Count: > 0 } starts)
        {
            foreach (var start in starts)
            {
                race.UnregisterRange(start);
            }

            starts.Clear();
        }

        state.RaceBlockRun++;
        race.BlockIndexX = blockX;
        race.BlockIndexY = blockY;
        race.BlockIndexZ = blockZ;
        race.BlockDimX = blockDimX;
        race.BlockDimY = blockDimY;
        race.BeginBlock();
        if (state.BlocksRunInPhases)
        {
            RegisterResumedRegions(state, linearBlock);
        }
    }

    private static void RegisterResumedRegions(ManagedBlockState state, int linearBlock)
    {
        if (state.PerBlockRegions is { } blockRegions &&
            state.PerBlockRegionCount is { } regionCounts &&
            (uint)linearBlock < (uint)blockRegions.Length &&
            (uint)linearBlock < (uint)regionCounts.Length &&
            blockRegions[linearBlock] is { } regions)
        {
            for (var i = 0; i < regionCounts[linearBlock]; i++)
            {
                if (regions[i] is { } region)
                {
                    RegisterSharedRegion(state, region, region.RaceGranule);
                }
            }
        }

        if (state.PerBlockDynamic is { } dynamicBlocks &&
            (uint)linearBlock < (uint)dynamicBlocks.Length &&
            dynamicBlocks[linearBlock] is { } dynamic)
        {
            for (var i = 0; i < dynamic.RegionCount; i++)
            {
                RegisterDynamicRegion(state, dynamic.Bytes, ref dynamic.Regions[i], dynamic.Regions[i].RaceGranule);
            }
        }
    }

    // The static declaration of shared memory that the running block reached: registered once in the block (every thread
    // reaches it), and moved when the region grew
    private static unsafe void RegisterSharedRegion(ManagedBlockState state, SharedRegion region, int granule)
    {
        if (state.Race is not { Active: true } race)
        {
            return;
        }

        var start = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(region.Bytes));
        if (region.RaceRun != state.RaceBlockRun)
        {
            region.RaceRun = state.RaceBlockRun;
            region.RaceStart = start;
            region.RaceLength = region.ByteLength;
            region.RaceGranule = granule;
            race.RegisterRange(start, region.ByteLength, granule, string.Empty,
                RaceRangeKind.SharedMemory);
            (state.RaceSharedStarts ??= []).Add(start);
        }
        else if (region.RaceStart != start || region.RaceLength != region.ByteLength)
        {
            // The region grew: a new array that holds a copy, or the same array with more of it in use
            race.ReplaceRange(region.RaceStart, start, region.ByteLength);
            if (state.RaceSharedStarts is { } starts && starts.IndexOf(region.RaceStart) is var index and >= 0)
            {
                starts[index] = start;
            }

            region.RaceStart = start;
            region.RaceLength = region.ByteLength;
        }
    }

    // The declaration of dynamic shared memory that the running block reached: a region of the block's array
    private static unsafe void RegisterDynamicRegion(ManagedBlockState state, byte[] bytes, ref DynamicRegion region,
        int granule)
    {
        if (state.Race is not { Active: true } race || region.Size == 0)
        {
            return;
        }

        var start = (nint)Unsafe.AsPointer(ref bytes[(int)region.Offset]);
        if (region.RaceRun != state.RaceBlockRun)
        {
            region.RaceRun = state.RaceBlockRun;
            region.RaceStart = start;
            region.RaceLength = region.Size;
            region.RaceGranule = granule;
            race.RegisterRange(start, (nint)region.Size, granule, string.Empty,
                RaceRangeKind.SharedMemory);
            (state.RaceSharedStarts ??= []).Add(start);
        }
        else if (region.RaceLength != region.Size)
        {
            // The last region of the block grew in place
            race.ReplaceRange(start, start, (nint)region.Size);
            region.RaceLength = region.Size;
        }
    }

    /// <summary>Registers a block of the device heap that a thread of the running launch took.</summary>
    /// <param name="block">The block.</param>
    /// <param name="size">The size in bytes.</param>
    internal static unsafe void RaceRegisterHeapBlock(void* block, int size)
    {
        if (size > 0 && GetActiveRace() is { } race)
        {
            race.RegisterRange((nint)block, size, 4, "device heap", RaceRangeKind.DeviceHeap);
        }
    }

    /// <summary>Drops a block of the device heap that a thread of the running launch freed.</summary>
    /// <param name="block">The block.</param>
    internal static unsafe void RaceUnregisterHeapBlock(void* block) => GetActiveRace()?.UnregisterRange((nint)block);

    // A thread arrived at a warp collective and published a record in <slot>: what it knows of the other lanes is kept for
    // the lanes that return from the call
    private static void RaceWarpArrive(int tid, int slot) => GetActiveRace()?.Arrive(tid, slot);

    // A lane returned from Gpu.SyncWarp: it learns what the lanes that took part in the call knew when they arrived
    private static void RaceWarpJoin(int tid, in WarpInstance instance, uint lanes)
    {
        if (GetActiveRace() is not { } race)
        {
            return;
        }

        Span<int> slots = stackalloc int[32];
        var count = 0;
        var warpBase = tid & ~31;
        for (var lane = 0; lane < 32; lane++)
        {
            if ((lanes & (1u << lane)) != 0u && FindWarpRecord(warpBase + lane, instance) is var slot and >= 0)
            {
                slots[count++] = slot;
            }
        }

        race.Join(tid, slots[..count]);
    }

    /// <summary>Allocates the arrays of the clocks that <c>Gpu.SyncWarp</c> needs, before the threads of the block run.</summary>
    internal static void RaceEnsureWarpArrays() => GetActiveRace()?.EnsureWarpArrays();
}
