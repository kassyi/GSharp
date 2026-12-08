#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A delegate type of its own that a method group converts to.</summary>
public delegate int DelegateSquareOp(int x);

/// <summary>Kernels that call a delegate through <c>Invoke</c>.</summary>
public static partial class DelegateEmissionDifferentialKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;


    // delegate.Invoke(x) is the call f(x)
    [GpuKernel]
    public static void InvokeCallKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        DelegateSquareOp own = Square;
        int accumulated = 0;
        Action<int> add = x => accumulated += x;
        add.Invoke(2);
        add.Invoke(v);
        Func<int, int> square = x => x * x;

        int col = t * 4;
        dst[col + 0] = own.Invoke(v);
        dst[col + 1] = accumulated;
        dst[col + 2] = square.Invoke(accumulated);
        dst[col + 3] = (own).Invoke(v) + square.Invoke(own.Invoke(2));
    }

    [GpuDeviceFunction]
    private static int InvokeCallDeviceFunction(int v)
    {
        DelegateSquareOp own = Square;
        return own.Invoke(v);
    }

    [GpuKernel]
    public static void InvokeCallDeviceFunctionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = InvokeCallDeviceFunction(Narrow(a[t]));
    }
}
