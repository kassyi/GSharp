#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>Kernels for <see cref="MathBigMulTests"/>: each thread multiplies one pair of operands.</summary>
public static partial class MathBigMulKernels
{
    [GpuKernel]
    public static void BigMulInt64Kernel(long[] a, long[] b, long[] high, long[] low)
    {
        int i = ThreadIndex.X;
        high[i] = Math.BigMul(a[i], b[i], out long lo);
        low[i] = lo;
    }

    [GpuKernel]
    public static void BigMulUInt64Kernel(ulong[] a, ulong[] b, ulong[] high, ulong[] low)
    {
        int i = ThreadIndex.X;
        high[i] = Math.BigMul(a[i], b[i], out ulong lo);
        low[i] = lo;
    }

    [GpuKernel]
    public static void BigMulInt32Kernel(int[] a, int[] b, long[] product, long[] aliasProduct)
    {
        int i = ThreadIndex.X;
        product[i] = Math.BigMul(a[i], b[i]);
        aliasProduct[i] = int.BigMul(a[i], b[i]);
    }

    [GpuKernel]
    public static void BigMulUInt32Kernel(uint[] a, uint[] b, ulong[] product, ulong[] aliasProduct)
    {
        int i = ThreadIndex.X;
        product[i] = Math.BigMul(a[i], b[i]);
        aliasProduct[i] = uint.BigMul(a[i], b[i]);
    }

    [GpuKernel]
    public static void BigMulNativeIntKernel(long[] a, long[] b, long[] high, long[] low)
    {
        int i = ThreadIndex.X;
        nint hi = nint.BigMul((nint)a[i], (nint)b[i], out nint lo);
        high[i] = hi;
        low[i] = lo;
    }

    [GpuKernel]
    public static void BigMulNativeUIntKernel(ulong[] a, ulong[] b, ulong[] high, ulong[] low)
    {
        int i = ThreadIndex.X;
        nuint hi = nuint.BigMul((nuint)a[i], (nuint)b[i], out nuint lo);
        high[i] = hi;
        low[i] = lo;
    }
}
