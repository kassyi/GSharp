#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>Kernels of delegate forms whose value on a device path has to equal what C# computes.</summary>
public static partial class DelegateEmissionDifferentialKernels
{
    // The result of a delegate is the result type of its Invoke, not the type of the body of the lambda
    [GpuDeviceFunction]
    private static float HalfOf(Func<int, float> f, int v) => f(v) / 2;

    [GpuDeviceFunction]
    private static long TwiceOf(Func<int, long> f, int v) => f(v) * 2;

    [GpuKernel]
    public static void DelegateResultConversionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = a[t];
        Func<int, long> wideLocal = x => x;
        Func<int, float> floatLocal = x => 3;
        Func<int, long> blockLocal = x =>
        {
            return x;
        };

        int col = t * 7;
        dst[col + 0] = (int)(HalfOf(x => 3, v) * 4);
        long twice = TwiceOf(x => x, v);
        dst[col + 1] = (int)twice;
        dst[col + 2] = (int)(twice >> 32);
        long local = wideLocal(v) * 2;
        dst[col + 3] = (int)local;
        dst[col + 4] = (int)(local >> 32);
        dst[col + 5] = (int)(floatLocal(v) / 2 * 4);
        dst[col + 6] = (int)(blockLocal(v) * 2 >> 32);
    }

    // The null of a delegate by default
    [GpuKernel]
    public static void NullDefaultLiteralKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = default;
        dst[t] = f(3);
    }

    [GpuKernel]
    public static void NullDefaultExpressionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<int, int> f = default(Func<int, int>);
        dst[t] = f(3);
    }

    [GpuKernel]
    public static void NullDefaultArgumentKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = ApplyNullable(default, 3);
    }

    // The null delegate of a parameter that is passed by in
    [GpuDeviceFunction]
    private static int ApplyIn(in Func<int, int> f, int v) => f(v);

    [GpuKernel]
    public static void NullInArgumentKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = ApplyIn(null, 3);
    }

    // f.Invoke(v), f.Invoke as a method group, an in parameter and a cast anonymous method
    [GpuKernel]
    public static void DelegateFormsKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> some = x => x + 1;
        Func<int, int> none = null;
        Func<int, int> group = some.Invoke;
        Func<int, int> cast = (Func<int, int>)delegate { return 7; };

        int col = t * 7;
        dst[col + 0] = some.Invoke(v);
        dst[col + 1] = none == null ? -1 : 0;
        dst[col + 2] = group(v);
        dst[col + 3] = group(v) + 1;
        dst[col + 4] = ApplyIn(x => x * 2, v);
        dst[col + 5] = ApplyIn(some, v);
        dst[col + 6] = cast(v) + v;
    }

    // The delegate is read where it is named, before its argument can assign it
    [GpuKernel]
    public static void DelegateOrderKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, int> p = Square;
        int first = p((p = Negate)(2));
        Func<int, int> q = Square;
        Func<int, int> r = Negate;
        r = Square;

        int col = t * 4;
        dst[col + 0] = first;
        dst[col + 1] = q(v);
        dst[col + 2] = r(v);
        dst[col + 3] = p(v);
    }
}
