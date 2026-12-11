#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>Kernels that call a delegate which is null.</summary>
public static partial class DelegateEmissionDifferentialKernels
{
    // A delegate parameter of a device function that holds a null delegate reaches NullReferenceException at its call
    [GpuDeviceFunction]
    private static int ApplyNullable(Func<int, int> f, int v) => f(v);

    [GpuKernel]
    public static void NullLiteralArgumentKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = ApplyNullable(null, 3);
    }

    [GpuKernel]
    public static void NullLocalArgumentKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = null;
        dst[t] = ApplyNullable(f, 3);
    }

    [GpuKernel]
    public static void NullInvokeLocalKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = null;
        dst[t] = f(3);
    }

    [GpuKernel]
    public static void NullInvokeMethodKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = null;
        dst[t] = f.Invoke(3);
    }

    [GpuKernel]
    public static void NullActionInvokeKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Action<int> f = null;
        dst[t] = 1;
        f(t);
        dst[t] = 2;
    }

    // A struct result of a null delegate: the call is not reached
    [GpuKernel]
    public static void NullStructResultKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, DelegatePair> f = null;
        dst[t] = f(t).A;
    }

    // The null tests of a delegate; a delegate that is not null is called without a check
    [GpuKernel]
    public static void NullComparisonKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> none = null;
        Func<int, int> some = x => x + 1;
        Func<int, int> group = Square;

        int col = t * 7;
        dst[col + 0] = none == null ? 1 : 0;
        dst[col + 1] = none != null ? 1 : 0;
        dst[col + 2] = some == null ? 1 : 0;
        dst[col + 3] = some != null ? 1 : 0;
        dst[col + 4] = none is null ? 1 : 0;
        dst[col + 5] = group is not null ? 1 : 0;
        dst[col + 6] = some(v) + group(2);
    }
}
