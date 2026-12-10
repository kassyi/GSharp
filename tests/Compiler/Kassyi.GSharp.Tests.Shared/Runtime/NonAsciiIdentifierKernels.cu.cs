using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

public struct NonAsciiPoint
{
    public int é;
    public int 変;
    public int 和 => é + 変;
}

public static partial class NonAsciiIdentifierKernels
{
    // The last UTF-8 byte of 変 (0x89) is a lead byte of Shift-JIS: a C++ compiler that reads the source in code page
    // 932 takes the character after the name into it. The names reach the C++ source of the native and the CUDA builds
    [GpuKernel]
    public static void NonAsciiNamesKernel(int[] o)
    {
        int é = 7;
        int 変数 = 3;
        int 変 = 2;
        NonAsciiPoint p = default;
        p.é = é;
        p.変 = 変数;
        o[変 - 2] = 計算(p.é + p.変, 変) * 1000 + p.和;
        o[1] = 補助(変数);

        static int 補助(int 値) => 値 * 3;
    }

    [GpuDeviceFunction]
    private static int 計算(int 値, int 倍) => 値 * 倍;
}
