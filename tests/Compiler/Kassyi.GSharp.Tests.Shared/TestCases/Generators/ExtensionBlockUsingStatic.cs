using Kassyi.GSharp.Core;
using static ExtensionBlockUsingStaticLib.Ext1;

namespace ExtensionBlockUsingStaticLib
{
    public static partial class Ext1
    {
        extension(int value)
        {
            [GpuDeviceFunction]
            public static int Twice(int x) => x * 2;
        }
    }

    // The same member in the same namespace: only the user's using static selects Ext1
    public static partial class Ext2
    {
        extension(int value)
        {
            [GpuDeviceFunction]
            public static int Twice(int x) => x * 3;
        }
    }
}

namespace ExtensionBlockUsingStaticApp
{
    public static partial class Kern
    {
        [GpuKernel]
        public static void K(int[] data)
        {
            data[0] = int.Twice(data[1]);
        }
    }
}
