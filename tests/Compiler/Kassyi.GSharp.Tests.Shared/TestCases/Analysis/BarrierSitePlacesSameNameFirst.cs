using Kassyi.GSharp.Core;

namespace BarrierSitePlacesSameNameCases;

public static class FirstWaiter
{
    [GpuDeviceFunction]
    public static void Wait()
    {
        Gpu.SyncThreads();
    }
}

// Two files of one name in different folders (the test gives them the paths): each holds a Gpu.SyncThreads at the same
// line and column, and the places name the file without its folder, so the texts of the two are equal
public static class Kernels
{
    [GpuKernel(Cooperative = true)]
    public static void TwoFilesOfOneNameKernel(int[] a)
    {
        FirstWaiter.Wait();
        SecondWaiter.Wait();
        Gpu.SyncGrid();
        a[ThreadIndex.X] = 1;
    }
}
