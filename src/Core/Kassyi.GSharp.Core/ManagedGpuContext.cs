using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kassyi.GSharp.Core;

/// <summary>
/// The thread context of the managed CPU path, which the code G# generates and the Core intrinsics read. For generated
/// code only: launch a kernel through its generated <c>Launch{Kernel}</c> method, and run its C# body with
/// <c>GpuExecution.Use(KernelExecution.CSharp)</c> of Kassyi.GSharp.Runtime.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static partial class ManagedGpuContext
{
    /// <summary>
    /// Gets or sets a value indicating whether the current thread is executing within a managed cooperative scheduler.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets the x-dimension thread index within the current thread block.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int ThreadIdxX { get; set; }

    /// <summary>
    /// Gets or sets the y-dimension thread index within the current thread block.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int ThreadIdxY { get; set; }

    /// <summary>
    /// Gets or sets the z-dimension thread index within the current thread block.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int ThreadIdxZ { get; set; }

    /// <summary>
    /// Gets or sets the x-dimension block index within the grid.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int BlockIdxX { get; set; }

    /// <summary>
    /// Gets or sets the y-dimension block index within the grid.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int BlockIdxY { get; set; }

    /// <summary>
    /// Gets or sets the z-dimension block index within the grid.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int BlockIdxZ { get; set; }

    /// <summary>
    /// Gets or sets the x-dimension size of each block.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int BlockDimX { get; set; }

    /// <summary>
    /// Gets or sets the y-dimension size of each block.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int BlockDimY { get; set; }

    /// <summary>
    /// Gets or sets the z-dimension size of each block.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int BlockDimZ { get; set; }

    /// <summary>
    /// Gets or sets the x-dimension size of the grid.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int GridDimX { get; set; }

    /// <summary>
    /// Gets or sets the y-dimension size of the grid.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int GridDimY { get; set; }

    /// <summary>
    /// Gets or sets the z-dimension size of the grid.
    /// For generated code only.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [field: ThreadStatic]
    public static int GridDimZ { get; set; }

    /// <summary>
    /// Set by generated code when the GPU thread being stepped reaches <c>Gpu.SyncGrid</c>, in the kernel or in any
    /// device function it calls; the managed launcher clears it before each step and reads it after. For generated code
    /// only.
    /// </summary>
    /// <remarks>
    /// The managed launcher steps one GPU thread at a time on one host thread, so a request set during a step belongs
    /// to that GPU thread, however deep the call that set it.
    /// </remarks>
    [field: ThreadStatic]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool GridSyncRequested { get; set; }

    // Gpu.GridStrideLoop stops the start and the step here: no int index reaches 2^31, so index + step never wraps
    // around in 32 bits
    private const ulong GridStrideLimit = 0x80000000ul;

    /// <summary>
    /// The first index of the calling thread in <c>Gpu.GridStrideLoop</c>: its linear rank in the launch, in the order
    /// of cooperative groups <c>grid.thread_rank()</c> (x fastest, blocks in the same order), saturated at 2^31. The
    /// same computation as <c>__gsharp_grid_stride_start</c> of the C++ preludes. For generated code and the Core
    /// implementation only.
    /// </summary>
    /// <returns>The rank of the thread, or 2^31 when it is 2^31 or more.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint GridStrideStart()
    {
        // Below 2^63: 65535 * 65535 * (2^31 - 1), as cooperative groups num_blocks() notes
        ulong block = ((ulong)(uint)BlockIdxZ * (uint)GridDimY + (uint)BlockIdxY) * (uint)GridDimX + (uint)BlockIdxX;
        if (block >= GridStrideLimit)
        {
            return (uint)GridStrideLimit;
        }

        ulong rank = block * ((ulong)(uint)BlockDimX * (uint)BlockDimY * (uint)BlockDimZ)
            + ((ulong)(uint)ThreadIdxZ * (uint)BlockDimY + (uint)ThreadIdxY) * (uint)BlockDimX + (uint)ThreadIdxX;
        return rank >= GridStrideLimit ? (uint)GridStrideLimit : (uint)rank;
    }

    /// <summary>
    /// The step of <c>Gpu.GridStrideLoop</c>: the number of threads in the launch, saturated at 2^31. The same
    /// computation as <c>__gsharp_grid_stride_step</c> of the C++ preludes. For generated code and the Core
    /// implementation only.
    /// </summary>
    /// <returns>The number of threads, or 2^31 when it is 2^31 or more.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint GridStrideStep()
    {
        ulong blocks = (ulong)(uint)GridDimX * (uint)GridDimY * (uint)GridDimZ;
        if (blocks >= GridStrideLimit)
        {
            return (uint)GridStrideLimit;
        }

        ulong threads = blocks * ((ulong)(uint)BlockDimX * (uint)BlockDimY * (uint)BlockDimZ);
        return threads >= GridStrideLimit ? (uint)GridStrideLimit : (uint)threads;
    }

    /// <summary>
    /// The count of <c>Gpu.GridStrideLoop</c>, evaluated once: a negative count runs no iteration, as <c>i &lt; n</c>
    /// does in C#. The same as <c>__gsharp_grid_stride_count</c> of the C++ preludes. For generated code and the Core
    /// implementation only.
    /// </summary>
    /// <param name="count">The count argument of the loop.</param>
    /// <returns><paramref name="count"/>, or 0 when it is negative.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint GridStrideCount(int count) => count < 0 ? 0u : (uint)count;

    /// <summary>
    /// Set by generated code when the GPU thread being stepped stops at <c>Gpu.SyncThreads</c>, in the kernel or in any
    /// device function it calls; the managed launcher clears it before each step and reads it after, like
    /// <see cref="GridSyncRequested"/>. For generated code only.
    /// </summary>
    /// <remarks>
    /// The launcher keeps the thread waiting at the barrier until every thread of its block that has not finished waits
    /// too, as on the GPU, where no thread passes a block barrier before the others have reached it.
    /// </remarks>
    [field: ThreadStatic]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static bool BlockBarrierRequested { get; set; }

    // The managed launcher of a cooperative kernel runs the grid in phases, each ending when every block has reached
    // Gpu.SyncGrid (#664). The GPU never completes a grid sync that a block, or thread 0 of a block, does not reach,
    // and a grid sync in a launch that is not cooperative is undefined there; the CPU paths report each with the same
    // text.

    /// <summary>
    /// Creates the exception for a block that finished while the other blocks of a cooperative kernel wait at
    /// <c>Gpu.SyncGrid</c>. For generated code only.
    /// </summary>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <param name="blockIndex">The linear index of the block.</param>
    /// <param name="gridDimX">The number of blocks in X.</param>
    /// <param name="gridDimY">The number of blocks in Y.</param>
    /// <returns>The exception to throw.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException BlockFinishedAtGridSync(
        string kernel, int blockIndex, uint gridDimX, uint gridDimY)
    {
        var block = (uint)blockIndex;
        return new InvalidOperationException(
            $"G#: block ({block % gridDimX},{block / gridDimX % gridDimY}," +
            $"{block / (gridDimX * gridDimY)}) of {kernel} " +
            "finished while other blocks wait at Gpu.SyncGrid; on the GPU the grid sync never completes");
    }

    /// <summary>
    /// Creates the exception for thread 0 of a block that finished while the other threads of its block wait at
    /// <c>Gpu.SyncGrid</c>. For generated code only.
    /// </summary>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <param name="blockX">The block's index in X.</param>
    /// <param name="blockY">The block's index in Y.</param>
    /// <param name="blockZ">The block's index in Z.</param>
    /// <returns>The exception to throw.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException RepresentativeFinishedAtGridSync(
        string kernel, int blockX, int blockY, int blockZ) =>
        new($"G#: thread (0,0,0) of block ({blockX},{blockY},{blockZ}) of {kernel} " +
            "finished while other threads of its " +
            "block wait at Gpu.SyncGrid; on the GPU the grid sync never completes");

    /// <summary>
    /// Creates the exception for <c>Gpu.SyncGrid</c> reached in a kernel that is not
    /// <c>[GpuKernel(Cooperative = true)]</c>. For generated code only.
    /// </summary>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <returns>The exception to throw.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException GridSyncInKernelThatIsNotCooperative(string kernel) =>
        new($"G#: Gpu.SyncGrid reached in {kernel}, which is not [GpuKernel(Cooperative = true)]");

    /// <summary>
    /// Creates the exception for a thread that waits at <c>Gpu.SyncThreads</c> while another thread of its block waits
    /// at <c>Gpu.SyncGrid</c>. For generated code only.
    /// </summary>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <param name="blockX">The block's index in X.</param>
    /// <param name="blockY">The block's index in Y.</param>
    /// <param name="blockZ">The block's index in Z.</param>
    /// <param name="blockDimX">The number of threads of a block in X.</param>
    /// <param name="blockDimY">The number of threads of a block in Y.</param>
    /// <param name="barrierThread">The linear index in the block of the thread that waits at the block barrier.</param>
    /// <param name="barrierPlace">The place of that <c>Gpu.SyncThreads</c> in the source.</param>
    /// <param name="gridSyncThread">The linear index in the block of the thread that waits at the grid sync.</param>
    /// <param name="gridSyncPlace">The place of that <c>Gpu.SyncGrid</c> in the source.</param>
    /// <returns>The exception to throw.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException BlockBarrierWhileGridSync(string kernel, int blockX, int blockY, int blockZ,
        uint blockDimX, uint blockDimY, int barrierThread, string barrierPlace, int gridSyncThread, string gridSyncPlace)
    {
        var barrier = (uint)barrierThread;
        var gridSync = (uint)gridSyncThread;
        var report =
            $"G#: thread ({barrier % blockDimX},{barrier / blockDimX % blockDimY},{barrier / (blockDimX * blockDimY)}) " +
            $"of block ({blockX},{blockY},{blockZ}) of {kernel} waits at Gpu.SyncThreads at {barrierPlace} while " +
            $"thread ({gridSync % blockDimX},{gridSync / blockDimX % blockDimY},{gridSync / (blockDimX * blockDimY)}) " +
            $"of its block waits at Gpu.SyncGrid at {gridSyncPlace}";
        const string Advice = "; every thread of a block must wait at the same barrier, or the GPU may never complete " +
            "the launch. Move Gpu.SyncThreads out of the branch that depends on the thread; remove it only where " +
            "Gpu.SyncGrid follows it directly";

        // [WHY] The native launcher keeps a message in a slot of 512 bytes (ErrorChannel.hpp), so a long kernel name or
        // long places would cut the advice there. Every path drops the advice when the whole text does not fit, and
        // cuts what still does not fit, so that all of them word the report alike
        return new InvalidOperationException(FitErrorSlot(report, report + Advice));
    }

    // The bytes of the text that the error slot of a native launch keeps (its 512 bytes less the terminator)
    private const int ErrorSlotTextBytes = 511;

    // The text when it fits the error slot, else the fallback, cut before the character that does not fit when it too is
    // longer (the slot cuts a message the same way)
    private static string FitErrorSlot(string fallback, string text)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) <= ErrorSlotTextBytes)
        {
            return text;
        }

        var end = 0;
        var bytes = 0;
        while (end < fallback.Length)
        {
            var length = char.IsHighSurrogate(fallback[end]) && end + 1 < fallback.Length ? 2 : 1;
            var width = System.Text.Encoding.UTF8.GetByteCount(fallback.AsSpan(end, length));
            if (bytes + width > ErrorSlotTextBytes)
            {
                break;
            }

            bytes += width;
            end += length;
        }

        return fallback[..end];
    }

    /// <summary>
    /// Throws <see cref="BlockBarrierWhileGridSync"/> when a thread of a block waits at <c>Gpu.SyncThreads</c> while
    /// another thread of it waits at <c>Gpu.SyncGrid</c>. For generated code only: the managed launcher of a kernel with
    /// a state machine calls it where no thread of the block can run, before it releases the block barrier.
    /// </summary>
    /// <param name="atBlockBarrier">Whether each thread of the launch waits at a block barrier.</param>
    /// <param name="atGridSync">Whether each thread of the launch waits at the grid sync.</param>
    /// <param name="blockStart">The index in the arrays of the block's first thread.</param>
    /// <param name="threadsPerBlock">The number of threads of a block.</param>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <param name="blockX">The block's index in X.</param>
    /// <param name="blockY">The block's index in Y.</param>
    /// <param name="blockZ">The block's index in Z.</param>
    /// <param name="blockDimX">The number of threads of a block in X.</param>
    /// <param name="blockDimY">The number of threads of a block in Y.</param>
    /// <param name="barrierPlaces">The place of the <c>Gpu.SyncThreads</c> that the kernel reaches, or the candidates.</param>
    /// <param name="gridSyncPlaces">The place of the <c>Gpu.SyncGrid</c> that the kernel reaches, or the candidates.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void ThrowIfBlockBarrierWhileGridSync(bool[] atBlockBarrier, bool[] atGridSync, int blockStart,
        int threadsPerBlock, string kernel, int blockX, int blockY, int blockZ, uint blockDimX, uint blockDimY,
        string barrierPlaces, string gridSyncPlaces)
    {
        var barrierThread = -1;
        var gridSyncThread = -1;
        for (var t = 0; t < threadsPerBlock; t++)
        {
            if (atBlockBarrier[blockStart + t])
            {
                if (barrierThread < 0)
                {
                    barrierThread = t;
                }
            }
            else if (atGridSync[blockStart + t] && gridSyncThread < 0)
            {
                gridSyncThread = t;
            }
        }

        if (barrierThread >= 0 && gridSyncThread >= 0)
        {
            throw BlockBarrierWhileGridSync(kernel, blockX, blockY, blockZ, blockDimX, blockDimY, barrierThread,
                barrierPlaces, gridSyncThread, gridSyncPlaces);
        }
    }

    /// <summary>
    /// Sets the thread coordinates of the GPU thread that the current host thread runs, and marks the context active.
    /// </summary>
    /// <param name="ctx">The GPU thread execution context.</param>
    internal static void SetThreadContext(in GpuThreadContext ctx)
    {
        IsActive = true;

        ThreadIdxX = ctx.ThreadIdxX;
        ThreadIdxY = ctx.ThreadIdxY;
        ThreadIdxZ = ctx.ThreadIdxZ;

        BlockIdxX = ctx.BlockIdxX;
        BlockIdxY = ctx.BlockIdxY;
        BlockIdxZ = ctx.BlockIdxZ;

        BlockDimX = ctx.BlockDimX;
        BlockDimY = ctx.BlockDimY;
        BlockDimZ = ctx.BlockDimZ;

        GridDimX = ctx.GridDimX;
        GridDimY = ctx.GridDimY;
        GridDimZ = ctx.GridDimZ;
    }

    /// <summary>
    /// Clears the thread context when execution is completed.
    /// </summary>
    internal static void ClearThreadContext() => IsActive = false;

    // Mocks for Warp Shuffle operations in Managed Execution. The lanes meet at the same instance of a shuffle
    // before they read each other's values (ManagedGpuContext.WarpRendezvous.cs)

    private const int MaxThreadsPerBlock = 1024;

    // The shuffles that CUDA leaves undefined throw InvalidOperationException with the place of the shuffle (#666): a
    // width that is not 1, 2, 4, 8, 16 or 32, and a source lane that does not exist in the block (the last warp of a
    // block whose size is not a multiple of 32). A source outside the caller's segment is defined: up and down return
    // the caller's own value, xor reads an earlier segment and returns the caller's own value for a later one, idx
    // reads lane srcLane % width of the segment (#692). The native CPU prelude (WarpAndHints.hpp) applies the same
    // rules.
    private static void CheckShuffleWidth(int width, string name, string location)
    {
        if (width is not (1 or 2 or 4 or 8 or 16 or 32))
        {
            throw new InvalidOperationException(
                $"G#: {name} at {location} has width {width}; " +
                "the width must be 1, 2, 4, 8, 16 or 32 (CUDA leaves the result undefined)");
        }
    }

    // How to avoid reading a lane that does not exist; a mask that leaves the lane out does not stop the read
    // (the native prelude, WarpAndHints.hpp, writes the same text)
    private const string MissingLaneHint =
        "(CUDA leaves the value undefined. Keep the source lane within the block by limiting delta, " +
        "srcLane or laneMask, or launch a multiple of 32 threads; the mask does not limit which lane is read)";

    private static int LinearThreadId => ThreadIdxZ * BlockDimY * BlockDimX + ThreadIdxY * BlockDimX + ThreadIdxX;

    /// <summary>
    /// The managed form of <c>Warp.ActiveMask()</c>, to which its stub forwards (the <c>managed</c> key of
    /// ptx_intrinsics.yml): the lanes of the calling thread's warp that exist in the block, as the native CPU prelude
    /// (WarpAndHints.hpp) computes them (#789). Outside a managed launch it throws <see cref="GpuOnlyException"/>.
    /// </summary>
    /// <returns>All 32 lanes, or fewer in the last warp of a block whose size is not a multiple of 32.</returns>
    /// <remarks>
    /// A call in a kernel or device function does not get here: the lowering makes it a meeting of the lanes
    /// that reach it together (<see cref="__gsharp_warp_active_mask_read{TFrame}"/>, #844), and GSH0062 reports one
    /// where it cannot.
    /// </remarks>
    internal static uint ActiveMask()
    {
        ThrowIfCSharpExecution("Warp.ActiveMask()");
        if (!IsActive)
        {
            return GpuOnlyException.Throw<uint>();
        }

        var lanes = BlockDimX * BlockDimY * BlockDimZ - (LinearThreadId & ~31);
        return lanes >= 32 ? 0xFFFFFFFFu : (1u << lanes) - 1u;
    }

    /// <summary>
    /// Internal mock for warp shuffle down. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the shuffle is in.</param>
    /// <param name="site">The number of the shuffle in the body of its function.</param>
    /// <param name="mask">The thread mask.</param>
    /// <param name="val">The value to shuffle.</param>
    /// <param name="delta">The lane offset.</param>
    /// <param name="width">The logical warp width.</param>
    /// <param name="location">The place of the shuffle in the C# source, for the error message.</param>
    /// <returns>The shuffled value.</returns>
    /// <exception cref="InvalidOperationException">The width or the source lane is undefined on CUDA.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T __gsharp_warp_shuffle_read_down_sync<TFrame, T>(int root, ref TFrame frame, int site, uint mask,
        T val, uint delta, int width, string location) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        const string Name = "Warp.ShuffleDownSync";
        var instance = BeginWarpRead(ref frame, site);
        var linearTid = LinearThreadId;
        CheckShuffleWidth(width, Name, location);
        var laneId = linearTid % 32;
        var logicalLane = laneId % width;
        // PTX shfl.sync uses only the low 5 bits of the lane offset
        var srcLogicalLane = logicalLane + (int)(delta & 31u);
        return srcLogicalLane >= width
            ? val
            : ReadShuffleLane<T>(linearTid, instance, mask, laneId - logicalLane + srcLogicalLane, Name, location);
    }

    /// <summary>
    /// Internal mock for warp shuffle up. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the shuffle is in.</param>
    /// <param name="site">The number of the shuffle in the body of its function.</param>
    /// <param name="mask">The thread mask.</param>
    /// <param name="val">The value to shuffle.</param>
    /// <param name="delta">The lane offset.</param>
    /// <param name="width">The logical warp width.</param>
    /// <param name="location">The place of the shuffle in the C# source, for the error message.</param>
    /// <returns>The shuffled value.</returns>
    /// <exception cref="InvalidOperationException">The width or the source lane is undefined on CUDA.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T __gsharp_warp_shuffle_read_up_sync<TFrame, T>(int root, ref TFrame frame, int site, uint mask,
        T val, uint delta, int width, string location) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        const string Name = "Warp.ShuffleUpSync";
        var instance = BeginWarpRead(ref frame, site);
        var linearTid = LinearThreadId;
        CheckShuffleWidth(width, Name, location);
        var laneId = linearTid % 32;
        var logicalLane = laneId % width;
        // PTX shfl.sync uses only the low 5 bits of the lane offset
        var offset = (int)(delta & 31u);
        return logicalLane < offset
            ? val
            : ReadShuffleLane<T>(linearTid, instance, mask, laneId - offset, Name, location);
    }

    /// <summary>
    /// Internal mock for warp shuffle XOR. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the shuffle is in.</param>
    /// <param name="site">The number of the shuffle in the body of its function.</param>
    /// <param name="mask">The thread mask.</param>
    /// <param name="val">The value to shuffle.</param>
    /// <param name="delta">The lane XOR mask.</param>
    /// <param name="width">The logical warp width.</param>
    /// <param name="location">The place of the shuffle in the C# source, for the error message.</param>
    /// <returns>The shuffled value.</returns>
    /// <exception cref="InvalidOperationException">The width or the source lane is undefined on CUDA.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T __gsharp_warp_shuffle_read_xor_sync<TFrame, T>(int root, ref TFrame frame, int site, uint mask,
        T val, int delta, int width, string location) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        const string Name = "Warp.ShuffleXorSync";
        var instance = BeginWarpRead(ref frame, site);
        var linearTid = LinearThreadId;
        CheckShuffleWidth(width, Name, location);
        var laneId = (uint)(linearTid % 32);
        // CUDA lets a group of width lanes read its own group and the earlier ones; a later group gives the caller's
        // own value (PTX shfl.bfly reads lane j when j <= maxLane, the last lane of the caller's group). PTX uses only
        // the low 5 bits of the lane mask
        var srcLane = laneId ^ ((uint)delta & 31u);
        return srcLane > (laneId | ((uint)width - 1u))
            ? val
            : ReadShuffleLane<T>(linearTid, instance, mask, (int)srcLane, Name, location);
    }

    /// <summary>
    /// Internal mock for warp shuffle direct read. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the shuffle is in.</param>
    /// <param name="site">The number of the shuffle in the body of its function.</param>
    /// <param name="mask">The thread mask.</param>
    /// <param name="val">The value to shuffle.</param>
    /// <param name="srcLane">The source lane ID; CUDA reads lane srcLane % width of the caller's segment.</param>
    /// <param name="width">The logical warp width.</param>
    /// <param name="location">The place of the shuffle in the C# source, for the error message.</param>
    /// <returns>The shuffled value.</returns>
    /// <exception cref="InvalidOperationException">The width or the source lane is undefined on CUDA.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static T __gsharp_warp_shuffle_read_sync<TFrame, T>(int root, ref TFrame frame, int site, uint mask, T val,
        int srcLane, int width, string location) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        const string Name = "Warp.ShuffleSync";
        var instance = BeginWarpRead(ref frame, site);
        var linearTid = LinearThreadId;
        CheckShuffleWidth(width, Name, location);
        var laneId = linearTid % 32;
        var logicalLane = laneId % width;
        return ReadShuffleLane<T>(linearTid, instance, mask, laneId - logicalLane + (srcLane & (width - 1)), Name,
            location);
    }

    private static unsafe bool RawBitsEqual<T>(T a, T b) where T : unmanaged
    {
        if (sizeof(T) == 4)
        {
            return Unsafe.As<T, uint>(ref a) == Unsafe.As<T, uint>(ref b);
        }

        if (sizeof(T) == 8)
        {
            return Unsafe.As<T, ulong>(ref a) == Unsafe.As<T, ulong>(ref b);
        }

        if (sizeof(T) == 1)
        {
            return Unsafe.As<T, byte>(ref a) == Unsafe.As<T, byte>(ref b);
        }

        if (sizeof(T) == 2)
        {
            return Unsafe.As<T, ushort>(ref a) == Unsafe.As<T, ushort>(ref b);
        }

        var spanA = new ReadOnlySpan<byte>(&a, sizeof(T));
        var spanB = new ReadOnlySpan<byte>(&b, sizeof(T));
        return spanA.SequenceEqual(spanB);
    }

    /// <summary>
    /// Internal mock for <c>Gpu.MatchAnySync</c>. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the call is in.</param>
    /// <param name="site">The number of the call in the body of its function.</param>
    /// <param name="mask">The participating lane mask.</param>
    /// <param name="val">The value to compare.</param>
    /// <param name="location">The place of the call in the C# source, for the error message.</param>
    /// <returns>The bitmask of participating lanes whose value equals <paramref name="val"/>.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint __gsharp_warp_match_any_read_sync<TFrame, T>(int root, ref TFrame frame, int site, uint mask,
        T val, string location) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        const string Name = "Gpu.MatchAnySync";
        var instance = BeginWarpRead(ref frame, site);
        var linearTid = LinearThreadId;
        var lanes = GetVoteLanes(linearTid, instance, mask, Name, location);
        var result = 0u;
        for (var srcLane = 0; srcLane < 32; srcLane++)
        {
            if ((lanes & (1u << srcLane)) != 0u &&
                RawBitsEqual(ReadShuffleLane<T>(linearTid, instance, mask, srcLane, Name, location), val))
            {
                result |= 1u << srcLane;
            }
        }

        return result;
    }

    /// <summary>
    /// Internal mock for <c>Gpu.MatchAllSync</c>. Do not use directly.
    /// </summary>
    /// <typeparam name="TFrame">The frame of the state machine.</typeparam>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="root">Unused: the managed path keeps the published values itself.</param>
    /// <param name="frame">The frame the call is in.</param>
    /// <param name="site">The number of the call in the body of its function.</param>
    /// <param name="mask">The participating lane mask.</param>
    /// <param name="val">The value to compare.</param>
    /// <param name="pred">Set to 1 when all participating lanes match, or 0 otherwise.</param>
    /// <param name="location">The place of the call in the C# source, for the error message.</param>
    /// <returns>The participating lanes when all of them match, or 0 otherwise.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static uint __gsharp_warp_match_all_read_sync<TFrame, T>(int root, ref TFrame frame, int site, uint mask,
        T val, ref int pred, string location) where TFrame : IManagedWarpFrame where T : unmanaged
    {
        const string Name = "Gpu.MatchAllSync";
        var instance = BeginWarpRead(ref frame, site);
        var linearTid = LinearThreadId;
        var lanes = GetVoteLanes(linearTid, instance, mask, Name, location);
        var allEqual = true;
        for (var srcLane = 0; srcLane < 32 && allEqual; srcLane++)
        {
            if ((lanes & (1u << srcLane)) != 0u &&
                !RawBitsEqual(ReadShuffleLane<T>(linearTid, instance, mask, srcLane, Name, location), val))
            {
                allEqual = false;
            }
        }

        pred = allEqual ? 1 : 0;
        return allEqual ? lanes : 0u;
    }
}
