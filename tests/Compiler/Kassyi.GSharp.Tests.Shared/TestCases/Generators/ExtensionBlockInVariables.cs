using Kassyi.GSharp.Core;

namespace ExtensionBlockInCase;

public struct Point
{
    public int X;
    public int Y;
}

public struct Holder
{
    public Point Inner;
    public Point Prop => Inner;
}

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Pick(in int x) => x + 200;
    }
}

public static partial class Kern
{
    [GpuDeviceFunction]
    public static Point GetPoint() => new Point { X = 1 };

    [GpuKernel]
    public static void K(int[] data)
    {
        int i = 1;
        Point p = GetPoint();
        Holder h = default;
        data[0] = int.Pick(data[i]);
        data[1] = int.Pick(p.X);
        data[2] = int.Pick(GetPoint().X);
        data[3] = int.Pick(h.Prop.X);
        data[4] = int.Pick(h.Inner.X);
    }
}
