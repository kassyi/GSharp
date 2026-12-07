using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace ExtensionBlockCallerInfoCase;

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Line(int x, [CallerLineNumber] int line = 0) => x * 10000 + line;

        [GpuDeviceFunction]
        public static int Both(int x, int y = 4, [CallerLineNumber] int line = 0) => x + y + line;
    }

    [GpuDeviceFunction]
    public static int Line(int x) => x + 1000000;

    [GpuDeviceFunction]
    public static int Both(int x, int y) => x + y + 1000000;
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        data[0] = int.Line(1);
        data[1] = int.Line(2, 99);
        data[2] = int.Both(1);
        data[3] = int.Both(1, 2);
    }
}
