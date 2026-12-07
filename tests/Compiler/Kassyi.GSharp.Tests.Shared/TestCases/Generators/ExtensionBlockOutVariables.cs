using Kassyi.GSharp.Core;

namespace ExtensionBlockOutCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Split(out long x)
        {
            x = 7;
            return 1;
        }

        [GpuDeviceFunction]
        public static int Chain(out long x, long y)
        {
            x = y + 1;
            return 3;
        }

        [GpuDeviceFunction]
        public static int Pair(int a, out long x)
        {
            x = a + 70;
            return 2;
        }
    }

    [GpuDeviceFunction]
    public static int Split(out int x)
    {
        x = 3;
        return 1000;
    }

    [GpuDeviceFunction]
    public static int Chain(out int x, long y)
    {
        x = (int)y;
        return 3000;
    }

    [GpuDeviceFunction]
    public static int Pair(int a, out int x)
    {
        x = a + 30;
        return 2000;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(long[] data)
    {
        data[0] = int.Split(out var x) + x;
        data[1] = int.Split(out _);
        data[2] = int.Split(out long y) + y;
        data[3] = int.Pair(Helper(out var h), out var z) + z + h;
        data[4] = int.Pair(Helper(out var g), out var _) + g;
        data[5] = int.Pair(Helper(out var k) + k, out var m) + m;
        data[6] = int.Chain(out var c, 9) + c;
    }

    [GpuDeviceFunction]
    private static int Helper(out int v)
    {
        v = 5;
        return 4;
    }
}
