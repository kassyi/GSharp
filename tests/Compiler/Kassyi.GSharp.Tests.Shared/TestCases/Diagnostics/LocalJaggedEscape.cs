using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Diagnostics;

public static partial class LocalJaggedEscapeCases
{
    [GpuDeviceFunction]
    public static int[][] Make(int[] a) { var r = new int[1][]; r[0] = a; return r; }

    [GpuKernel]
    public static void ReturnedRowsKernel(int[] a, int[] o) { var rows = Make(a); o[0] = rows[0][0]; }

    [GpuKernel]
    public static void NonConstantRowsKernel(int[] a, int[] o, int n) { var rows = new int[n][]; rows[0] = a; o[0] = rows[0][0]; }
}
