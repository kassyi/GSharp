#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>Kernels that pass delegates to a device function.</summary>
public static partial class DelegateEmissionDifferentialKernels
{
    [GpuDeviceFunction]
    private static int Negate(int x) => -x;


    // A delegate as a parameter of a device function
    [GpuDeviceFunction]
    private static int Apply(Func<int, int> f, int v) => f(v);

    [GpuDeviceFunction]
    private static int ApplyTwice(Func<int, int> f, int v) => Apply(f, Apply(f, v));

    [GpuDeviceFunction]
    private static void InvokeAction(Action<int> action, int v) => action(v);

    [GpuDeviceFunction]
    private static long ApplyWide(Func<int, long> f, int v) => f(v);

    [GpuDeviceFunction]
    private static int ApplyOwn(DelegateSquareOp f, int v) => f.Invoke(v);

    [GpuKernel]
    public static void DelegateParameterKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        int offset = t & 7;
        int seen = 0;
        Func<int, int> shifted = x => x + offset;

        int col = t * 7;
        dst[col + 0] = Apply(x => x * 3 + offset, v);
        dst[col + 1] = Apply(Square, v);
        dst[col + 2] = ApplyTwice(shifted, v);
        InvokeAction(x => seen += x, v);
        InvokeAction(x => seen += 2 * x, v);
        dst[col + 3] = seen;
        dst[col + 4] = (int)(ApplyWide(x => (long)x * 3000000000L, v) / 1000000000L);
        dst[col + 5] = ApplyOwn(Square, v) + ApplyOwn(x => -x, v);
        dst[col + 6] = Apply(Negate, v) + Apply(Square, offset);
    }
}
