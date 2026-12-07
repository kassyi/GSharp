using ExtensionBlockSplitA;
using Kassyi.GSharp.Core;

namespace ExtensionBlockSplitA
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

namespace ExtensionBlockSplitApp
{
    public static partial class Kern
    {
        [GpuKernel]
        public static void First(int[] data)
        {
            data[0] = int.Twice(data[1]);
        }
    }
}
