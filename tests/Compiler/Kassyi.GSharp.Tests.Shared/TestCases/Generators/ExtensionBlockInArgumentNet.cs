using Kassyi.GSharp.Core;

namespace ExtensionBlockNetCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Pick(in int x) => x + 200;
    }

    [GpuDeviceFunction]
    public static int Pick(int x) => x + 300;
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        int v = data[1];
        // A variable: written as in v, which binds the block's member
        data[0] = int.Pick(v);
        // Not a variable: C# passes a temporary, which no written form of the static call can do next to Pick(int)
        data[2] = int.Pick(data[1] + 1);
    }
}
