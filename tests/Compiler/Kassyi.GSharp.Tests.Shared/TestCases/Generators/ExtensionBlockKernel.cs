using Kassyi.GSharp.Core;

namespace ExtensionBlockKernelCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuKernel]
        public static void InBlock(int[] data)
        {
            data[0] = 1;
        }
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void Other(int[] data)
    {
        data[0] = 2;
    }
}
