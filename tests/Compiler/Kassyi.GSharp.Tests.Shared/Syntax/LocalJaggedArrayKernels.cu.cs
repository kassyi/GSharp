#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// An array of arrays that device code builds from kernel arrays (the outer array has a constant size) is passed on to a
/// device function and aliases the arrays it holds, as in C#.
/// </summary>
public static partial class LocalJaggedArrayKernels
{
    [GpuDeviceFunction]
    public static int RowsValue(int[][] rows, int index) => (rows[0][index] * 100) + rows[1][index] + rows.Length;

    [GpuKernel]
    public static void LocalJaggedKernel(int[] first, int[] second, int[] o)
    {
        int t = ThreadIndex.X;
        int[][] rows = new int[2][];
        rows[0] = first;
        rows[1] = second;
        o[t] = RowsValue(rows, t);
        rows[1][t] += 1000;
    }
}
