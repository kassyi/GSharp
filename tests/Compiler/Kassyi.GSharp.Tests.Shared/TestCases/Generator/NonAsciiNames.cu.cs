using System;
using Kassyi.GSharp.Core;

namespace NonAsciiTest
{
    // Names with characters outside ASCII in every place that G# spells a user name in the C++ source: a struct member
    // (field, property, backing field of a property that uses the field keyword, hidden field of a primary
    // constructor), a device function and its parameter, a local, a local function and its parameter
    public struct Punkt
    {
        public int é;
        public int 変;
        public int 和 => é + 変;
        public int 値 { get; set => field = value; }
    }

    public partial struct Paar(int 左, int 右)
    {
        [GpuDeviceFunction]
        public int 積() => 左 * 右;
    }

    public static partial class Kernels
    {
        [GpuDeviceFunction]
        public static int 計算(int 値, int 倍) => 値 * 倍;

        [GpuKernel]
        public static void Run(int[] o)
        {
            int é = 7;
            int 変数 = 3;
            int 変 = 2;
            Punkt p = default;
            p.é = é;
            p.変 = 変数;
            p.値 = 変;
            var q = new Paar(変数, 変);
            o[変 - 2] = 計算(p.é + p.変, 変) * 1000 + p.和;
            o[1] = 補助(変数) + p.値;
            o[2] = q.積();

            static int 補助(int 値) => 値 * 3;
        }
    }
}
