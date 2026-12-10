#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A delegate type of its own with parameters, which an anonymous method converts to without a list.</summary>
public delegate int DelegateTwoArgumentOp(int x, int y);

/// <summary>A delegate type of its own with a <c>ref</c> parameter.</summary>
public delegate void DelegateRefOp(ref int x);

/// <summary>Kernels with an anonymous method that has no parameter list.</summary>
public static partial class DelegateEmissionDifferentialKernels
{
    // An anonymous method without a parameter list converts to a delegate type with parameters
    [GpuKernel]
    public static void AnonymousMethodWithoutParameterListKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        DelegateSquareOp constant = delegate { return 7; };
        DelegateTwoArgumentOp two = delegate { return 9; };
        int counted = 0;
        Action<int> count = delegate { counted++; };
        count(v);
        count(v);
        DelegateRefOp touch = delegate { counted += 10; };
        int unused = v;
        touch(ref unused);
        Func<int, long> wide = delegate { return 5000000000L; };

        int col = t * 5;
        dst[col + 0] = constant(v) + v;
        dst[col + 1] = two(v, 3);
        dst[col + 2] = counted;
        dst[col + 3] = unused == v ? 1 : 0;
        dst[col + 4] = (int)(wide(v) / 1000000000L);
    }

    [GpuDeviceFunction]
    private static int AnonymousMethodWithoutParameterListDeviceFunction(int t)
    {
        DelegateSquareOp f = delegate { return 7; };
        return f(t) + t;
    }

    [GpuKernel]
    public static void AnonymousMethodWithoutParameterListDeviceFunctionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = AnonymousMethodWithoutParameterListDeviceFunction(Narrow(a[t]));
    }
}
