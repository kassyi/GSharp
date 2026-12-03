using Kassyi.GSharp.Core;

namespace ExtensionBlockCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Twice(int x) => x * 2;

        [GpuDeviceFunction]
        public static int Twice(long x) => (int)x * 3;

        // The class has its own Rescale(int): int.Rescale(x) calls this one
        [GpuDeviceFunction]
        public static int Rescale(long x) => (int)x * 7;
    }

    extension(long other)
    {
        [GpuDeviceFunction]
        public static int Twice(short x) => x * 4;
    }

    [GpuDeviceFunction]
    public static int Twice(byte x) => x * 5;

    [GpuDeviceFunction]
    public static int Rescale(int x) => x * 10;

    [GpuDeviceFunction]
    public static int Chain(int x) => int.Twice(x) + 1;
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        data[0] = int.Twice(data[1]);
        data[2] = int.Twice((long)data[1]);
        data[3] = long.Twice((short)data[1]);
        data[4] = Ext.Twice((byte)data[1]);
        data[5] = Ext.Chain(data[1]);
        data[6] = int.Rescale(data[1]);
    }
}
