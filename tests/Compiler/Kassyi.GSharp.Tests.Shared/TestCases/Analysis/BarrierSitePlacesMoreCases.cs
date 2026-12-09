using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace BarrierSitePlacesMoreCases;

// More inputs of BarrierSitePlacesTests: the forms of a device function that a kernel reaches (a local function, a generic
// method, a method of a struct) and a kernel whose grid aggregate is not a barrier
public partial struct Waiter
{
    [GpuDeviceFunction]
    public void Wait()
    {
        Gpu.SyncThreads();
    }
}

public static partial class Kernels
{
    [GpuDeviceFunction]
    public static T WaitGeneric<T>(T value)
    {
        Gpu.SyncThreads();
        return value;
    }

    [GpuKernel(Cooperative = true)]
    public static void LocalFunctionKernel(int[] a)
    {
        void WaitHere()
        {
            Gpu.SyncThreads();
        }

        if (ThreadIndex.X == 0) WaitHere();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void GenericDeviceFunctionKernel(int[] a)
    {
        if (ThreadIndex.X == 0) a[0] = WaitGeneric(a[0]);
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void StructMethodKernel(int[] a)
    {
        var waiter = new Waiter();
        if (ThreadIndex.X == 0) waiter.Wait();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    // The grid aggregate is a computation of each thread, not a barrier: the kernel has no grid sync of its own
    [GpuKernel(Cooperative = true)]
    public static void GridAggregateKernel(int[] a)
    {
        a[ThreadIndex.X] = a.AsStackEnumerable().AsParallel().Sum();
    }

    [GpuKernel(Cooperative = true)]
    public static void BarrierBeforeAndGridSyncAfterGridAggregateKernel(int[] a)
    {
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        a[ThreadIndex.X] = a.AsStackEnumerable().AsParallel().Sum();
        Gpu.SyncGrid();
    }
}
