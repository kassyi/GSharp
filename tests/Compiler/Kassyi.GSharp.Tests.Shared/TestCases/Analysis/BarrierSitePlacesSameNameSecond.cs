using Kassyi.GSharp.Core;

namespace BarrierSitePlacesSameNameCases;

public static class SecondWaiter
{
    [GpuDeviceFunction]
    public static void Wait()
    {
        Gpu.SyncThreads();
    }
}
