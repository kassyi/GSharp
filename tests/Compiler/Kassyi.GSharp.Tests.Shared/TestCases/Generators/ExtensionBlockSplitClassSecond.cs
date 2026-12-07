using ExtensionBlockSplitB;
using Kassyi.GSharp.Core;

namespace ExtensionBlockSplitB
{
    public static partial class Ext
    {
        extension(int value)
        {
            [GpuDeviceFunction]
            public static int Twice(int x) => x * 3;

            [GpuDeviceFunction]
            public static int Twice(long x) => (int)x * 5;
        }
    }
}

namespace ExtensionBlockSplitApp
{
    public static partial class Kern
    {
        [GpuKernel]
        public static void Second(int[] data)
        {
            data[2] = int.Twice(1L);
        }
    }
}
