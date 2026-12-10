using Kassyi.GSharp.Core;

namespace BarrierSitePlacesCases;

// The inputs of BarrierSitePlacesTests: the Gpu.SyncThreads and Gpu.SyncGrid calls that a kernel reaches, in the kernel,
// in device functions and in the body of Gpu.SyncGrid
public static partial class Kernels
{
    [GpuDeviceFunction]
    public static void WaitForBlock()
    {
        Gpu.SyncThreads();
    }

    [GpuDeviceFunction]
    public static void WaitForBlockTwice()
    {
        WaitForBlock();
        WaitForBlock();
    }

    [GpuDeviceFunction]
    public static void PingBarrier(int depth)
    {
        Gpu.SyncThreads();
        if (depth > 0) PongBarrier(depth - 1);
    }

    [GpuDeviceFunction]
    public static void PongBarrier(int depth)
    {
        if (depth > 0) PingBarrier(depth - 1);
    }

    [GpuKernel(Cooperative = true)]
    public static void OnlyTheKernelKernel(int[] a)
    {
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void InDeviceFunctionKernel(int[] a)
    {
        if (ThreadIndex.X == 0) WaitForBlock();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void SameFunctionTwiceKernel(int[] a)
    {
        WaitForBlockTwice();
        WaitForBlock();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void InGridSyncBodyKernel(int[] a)
    {
        Gpu.SyncGrid(() =>
        {
            a[ThreadIndex.X] = 1;
            if (ThreadIndex.X == 0) Gpu.SyncThreads();
            a[ThreadIndex.X] += 1;
        });
    }

    [GpuKernel(Cooperative = true)]
    public static void RecursiveFunctionsKernel(int[] a)
    {
        PingBarrier(2);
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void NoBarrierKernel(int[] a)
    {
        a[ThreadIndex.X] = 1;
    }

    [GpuKernel(Cooperative = true)]
    public static void ThreeGridSyncsKernel(int[] a)
    {
        Gpu.SyncGrid();
        Gpu.SyncGrid();
        if (ThreadIndex.X == 0) Gpu.SyncThreads();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }
}
