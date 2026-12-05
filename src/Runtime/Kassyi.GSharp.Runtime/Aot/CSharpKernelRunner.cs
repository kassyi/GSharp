using System.ComponentModel;
using System.Runtime.ExceptionServices;

namespace Kassyi.GSharp.Runtime.Aot;

/// <summary>
/// Runs the C# body of a kernel once per GPU thread of a launch, one thread after another, for
/// <see cref="KernelExecution.CSharp"/>. For generated code only: the generated <c>Launch{Kernel}</c> method calls it
/// inside a <see cref="GpuExecution.Use"/> scope of <see cref="KernelExecution.CSharp"/>.
/// </summary>
/// <remarks>
/// The threads run on a host thread of their own, which starts with no thread context and ends with none, so a failing
/// GPU thread never leaves a context behind on the caller's thread. Each GPU thread runs with its coordinates set, as
/// <c>ThreadIndex</c>, <c>BlockIndex</c>, <c>BlockDimension</c> and <c>GridDimension</c> read them; the operations
/// that need the other threads of the block or grid throw (<c>Gpu.SyncThreads()</c>, <c>SharedMemory&lt;T&gt;</c>).
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CSharpKernelRunner
{
    // The order of the GPU threads in this asynchronous flow: null for the order of their linear index. The
    // differential tests run a kernel in several orders; a result that depends on the order is a data race
    private static readonly AsyncLocal<Func<CSharpLaunchDimensions, int[]>?> s_threadOrder = new();

    /// <summary>
    /// Runs <paramref name="thread"/> once per GPU thread of the launch, in the order of the linear thread index
    /// (blocks in the order x, y, z, and the threads of a block in the same order), each with its thread context set.
    /// For generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="thread">The call of the kernel, given the linear index of the GPU thread.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is 0.</exception>
    /// <remarks>
    /// A GPU thread that throws ends there and the other threads run to their end, as a failing thread ends on the GPU;
    /// the run then rethrows the first exception in the thread order with its stack trace. A
    /// <see cref="CSharpExecutionUnsupportedException"/> ends the run at once: no thread of it has a C# value.
    /// </remarks>
    public static void Run(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY, uint blockDimZ,
        Action<long> thread) =>
        RunCore(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, thread, managedFallback: false);

    /// <summary>
    /// Runs <paramref name="thread"/> as <see cref="Run"/> does, for the managed path of a kernel that has no generated
    /// copy because its body names a file-local type (GSH0119): an operation that cannot run one GPU thread at a time
    /// throws <see cref="CSharpExecutionUnsupportedException"/> with a message about that path, not about
    /// <see cref="KernelExecution.CSharp"/>, which is not the one running. For generated code only.
    /// </summary>
    /// <param name="gridDimX">The number of blocks in x.</param>
    /// <param name="gridDimY">The number of blocks in y.</param>
    /// <param name="gridDimZ">The number of blocks in z.</param>
    /// <param name="blockDimX">The number of threads per block in x.</param>
    /// <param name="blockDimY">The number of threads per block in y.</param>
    /// <param name="blockDimZ">The number of threads per block in z.</param>
    /// <param name="thread">The call of the kernel, given the linear index of the GPU thread.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is 0.</exception>
    public static void RunAsManagedFallback(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX,
        uint blockDimY, uint blockDimZ, Action<long> thread) =>
        RunCore(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, thread, managedFallback: true);

    private static void RunCore(uint gridDimX, uint gridDimY, uint gridDimZ, uint blockDimX, uint blockDimY,
        uint blockDimZ, Action<long> thread, bool managedFallback)
    {
        ArgumentNullException.ThrowIfNull(thread);
        var shape = new LaunchGeometry(gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ);
        var order = s_threadOrder.Value;
        ExceptionDispatchInfo? failure = null;
        var host = new Thread(() =>
        {
            try
            {
                RunThreads(shape, order, thread, managedFallback);
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                ManagedGpuContext.EndCSharpExecution();
            }
        })
        {
            Name = "G# C# kernel execution",
            IsBackground = true
        };
        host.Start();
        host.Join();
        failure?.Throw();
    }

    /// <summary>
    /// Creates the exception of a launch under <see cref="KernelExecution.CSharp"/> that cannot run as C#, such as a
    /// kernel that reaches a barrier. For generated code only.
    /// </summary>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <param name="reason">Why the kernel cannot run as C#, as the end of a sentence.</param>
    /// <returns>The exception to throw.</returns>
    public static CSharpExecutionUnsupportedException CannotRun(string kernel, string reason) =>
        new($"G#: {kernel} cannot run under KernelExecution.CSharp: {reason}. Launch it under " +
            "KernelExecution.Default or KernelExecution.Managed.");

    /// <summary>
    /// Throws <see cref="CannotRun"/> when the launch is under <see cref="KernelExecution.CSharp"/>. For generated code
    /// only: the launcher of a kernel that cannot run as C# calls it before it does any work.
    /// </summary>
    /// <param name="kernel">The kernel, as <c>Type.Method</c>.</param>
    /// <param name="reason">Why the kernel cannot run as C#, as the end of a sentence.</param>
    /// <exception cref="CSharpExecutionUnsupportedException">
    /// The current execution is <see cref="KernelExecution.CSharp"/>.
    /// </exception>
    public static void ThrowIfCSharp(string kernel, string reason)
    {
        if (GpuExecution.Current == KernelExecution.CSharp)
        {
            throw CannotRun(kernel, reason);
        }
    }

    /// <summary>
    /// Runs the GPU threads of the launches of the current asynchronous flow in the order that
    /// <paramref name="order"/> gives for the dimensions of a launch (a permutation of the linear indices), until the
    /// returned scope is disposed. For the differential tests, which run a kernel in several orders and check that
    /// each launch has the dimensions they expect.
    /// </summary>
    /// <param name="order">
    /// The linear thread indices in the order to run them, given the dimensions of the launch.
    /// </param>
    /// <returns>The scope, which restores the previous order when disposed.</returns>
    internal static IDisposable UseThreadOrder(Func<CSharpLaunchDimensions, int[]> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var previous = s_threadOrder.Value;
        s_threadOrder.Value = order;
        return new ThreadOrderScope(previous);
    }

    private static void RunThreads(in LaunchGeometry shape, Func<CSharpLaunchDimensions, int[]>? order,
        Action<long> thread, bool managedFallback)
    {
        ExceptionDispatchInfo? first = null;
        if (order is null)
        {
            for (long id = 0; id < shape.ThreadCount; id++)
            {
                RunThread(shape, id, thread, managedFallback, ref first);
            }
        }
        else
        {
            foreach (var id in GetOrder(shape, order))
            {
                RunThread(shape, id, thread, managedFallback, ref first);
            }
        }

        first?.Throw();
    }

    // Runs one GPU thread; its exception ends only this thread and is kept when it is the first one
    private static void RunThread(in LaunchGeometry shape, long id, Action<long> thread, bool managedFallback,
        ref ExceptionDispatchInfo? first)
    {
        ManagedGpuContext.BeginCSharpThread(shape.ContextOf(id), managedFallback);
        try
        {
            thread(id);
        }
        catch (Exception ex) when (ex is not CSharpExecutionUnsupportedException)
        {
            first ??= ExceptionDispatchInfo.Capture(ex);
        }
    }

    // The ids of a custom order, checked to be a permutation, so that an order never skips or repeats a thread
    private static int[] GetOrder(in LaunchGeometry shape, Func<CSharpLaunchDimensions, int[]> order)
    {
        if (shape.ThreadCount > int.MaxValue)
        {
            throw new InvalidOperationException(
                $"A custom thread order covers at most {int.MaxValue} threads; the launch has {shape.ThreadCount}.");
        }

        var count = (int)shape.ThreadCount;
        var ids = order(shape.Dimensions(count));
        var seen = new bool[count];
        if (ids.Length != count)
        {
            throw new InvalidOperationException($"The thread order gave {ids.Length} ids for {count} threads.");
        }

        foreach (var id in ids)
        {
            if ((uint)id >= (uint)count || seen[id])
            {
                throw new InvalidOperationException($"The thread order is not a permutation of 0..{count - 1}: {id}.");
            }

            seen[id] = true;
        }

        return ids;
    }

    private sealed class ThreadOrderScope(Func<CSharpLaunchDimensions, int[]>? previous) : IDisposable
    {
        public void Dispose() => s_threadOrder.Value = previous;
    }
}

/// <summary>The dimensions of a launch under <see cref="KernelExecution.CSharp"/> and its number of threads.</summary>
/// <param name="GridDimX">The number of blocks in x.</param>
/// <param name="GridDimY">The number of blocks in y.</param>
/// <param name="GridDimZ">The number of blocks in z.</param>
/// <param name="BlockDimX">The number of threads per block in x.</param>
/// <param name="BlockDimY">The number of threads per block in y.</param>
/// <param name="BlockDimZ">The number of threads per block in z.</param>
/// <param name="ThreadCount">The number of GPU threads of the launch.</param>
internal readonly record struct CSharpLaunchDimensions(
    uint GridDimX,
    uint GridDimY,
    uint GridDimZ,
    uint BlockDimX,
    uint BlockDimY,
    uint BlockDimZ,
    int ThreadCount
);
