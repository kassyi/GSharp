using Kassyi.GSharp.Core;

namespace ExtensionBlockCrossA
{
    public static partial class Ext
    {
        extension(int value)
        {
            [GpuDeviceFunction]
            public static int Twice(int x) => x * 2;
        }
    }
}

namespace ExtensionBlockCrossB
{
    using ExtensionBlockCrossA;

    public static partial class Dev
    {
        [GpuDeviceFunction]
        public static int Mix(int x)
        {
            Gpu.SyncThreads();
            return int.Twice(x);
        }

        [GpuKernel]
        public static void K(int[] data)
        {
            int t = ThreadIndex.X;
            data[t] = Mix(data[t]);
        }
    }
}
