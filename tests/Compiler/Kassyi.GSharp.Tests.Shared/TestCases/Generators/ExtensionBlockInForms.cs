using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace ExtensionBlockInFormsCase;

[InlineArray(4)]
public struct Four
{
    private int _e;
}

public unsafe struct Fixed
{
    public fixed int B[4];
}

public struct Pair
{
    public int X;
    public int Y;
}

public partial struct Holder
{
    public Pair Inner;

    [GpuDeviceFunction]
    public int Go() => int.PickH(this) + int.PickI(Inner.X);
}

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int PickI(in int x) => x + 1;

        [GpuDeviceFunction]
        public static int PickH(in Holder h) => h.Inner.X + 2;
    }

    [GpuDeviceFunction]
    public static int PickI(int x) => x + 1000;

    [GpuDeviceFunction]
    public static int PickH(Holder h) => h.Inner.X + 2000;
}

public static partial class Kern
{
    [GpuKernel]
    public static void ThroughThis(int[] data)
    {
        Holder h = default;
        data[0] = h.Go();
    }

    [GpuKernel]
    public static unsafe void Forms(int[] data)
    {
        int x = data[1];
        Four f = default;
        int* p = &x;
        Fixed fx = default;
        data[0] = int.PickI(f[1]);
        data[2] = int.PickI(*p);
        data[3] = int.PickI(p[0]);
        data[4] = int.PickI(fx.B[1]);
    }

    [GpuKernel]
    public static void Hoisted(int[] data)
    {
        int v = data[1];
        Gpu.SyncThreads();
        data[0] = int.PickI(v);
        Pair p = default;
        p.X = v;
        Gpu.SyncThreads();
        data[2] = int.PickI(p.X);
    }
}
