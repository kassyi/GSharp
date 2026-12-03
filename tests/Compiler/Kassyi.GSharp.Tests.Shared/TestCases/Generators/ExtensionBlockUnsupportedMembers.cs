using Kassyi.GSharp.Core;

namespace ExtensionBlockUnsupportedCase;

public struct Vec
{
    public int X;
    public int Y;
}

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public int Doubled() => value * 2;

        public int Prop
        {
            [GpuDeviceFunction]
            get => value + 1;
        }

        public static int StaticProp
        {
            [GpuDeviceFunction]
            get => 7;
        }
    }

    extension(Vec v)
    {
        [GpuDeviceFunction]
        public int Sum() => v.X + v.Y;
    }

    extension<T>(T[] source)
    {
        [GpuDeviceFunction]
        public int Count() => source.Length;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data, Vec[] vecs)
    {
        data[0] = data[1].Doubled();
        data[2] = data[1].Prop;
        data[3] = int.StaticProp;
        data[4] = vecs[0].Sum();
        data[5] = data.Count();
    }
}
