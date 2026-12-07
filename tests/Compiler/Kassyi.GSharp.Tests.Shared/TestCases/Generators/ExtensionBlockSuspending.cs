using Kassyi.GSharp.Core;

namespace ExtensionBlockSuspendingCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int SyncAdd(int x)
        {
            Gpu.SyncThreads();
            return x + 1;
        }
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        int t = ThreadIndex.X;
        data[t] = int.SyncAdd(data[t]);
    }
}
