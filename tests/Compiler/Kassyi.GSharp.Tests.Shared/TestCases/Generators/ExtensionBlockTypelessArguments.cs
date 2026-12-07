using Kassyi.GSharp.Core;

namespace ExtensionBlockTypelessCase;

public struct Pt
{
    public int X;
}

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int TakePt(Pt p, int z) => p.X + z;

        [GpuDeviceFunction]
        public static int TakeNullable(long? n) => n.HasValue ? 1 : 2;

        [GpuDeviceFunction]
        public static int TakeFlag(Pt p, bool b) => b ? p.X : 0;

        [GpuDeviceFunction]
        public static int TakeBoth(Pt p, long? n, int z = 3) => p.X + z;
    }

    [GpuDeviceFunction]
    public static int TakePt(int p, int z) => p + z + 1000;
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        data[0] = int.TakePt(new(), 1);
        data[1] = int.TakePt(default, 2);
        data[2] = int.TakeNullable(null);
        data[3] = int.TakeBoth(default, default);
        data[4] = int.TakeBoth(z: 5, p: new(), n: null);
    }

    [GpuKernel]
    public static void K2(int[] data, bool flag)
    {
        data[0] = int.TakeFlag(flag ? new() : default, flag);
        data[1] = int.TakeFlag(flag ? default : new(), flag);
    }
}
