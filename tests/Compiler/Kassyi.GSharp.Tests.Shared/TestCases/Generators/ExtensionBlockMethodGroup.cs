using System;
using Kassyi.GSharp.Core;

namespace ExtensionBlockGroupCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Twice(int x) => x * 2;
    }

    [GpuDeviceFunction]
    public static int Twice(long x) => (int)x * 3;
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        Func<int, int> f = int.Twice;
        data[0] = f(data[1]);
    }
}
