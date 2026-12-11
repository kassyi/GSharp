#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>Kernels for <see cref="MathDivRemTests"/>: each thread divides one pair with <c>Math.DivRem</c>.</summary>
public static partial class MathDivRemKernels
{
    [GpuKernel]
    public static void DivRemInt32Kernel(int[] a, int[] b, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        quotient[i] = Math.DivRem(a[i], b[i], out int r);
        remainder[i] = r;
    }

    [GpuKernel]
    public static void DivRemInt64Kernel(long[] a, long[] b, long[] quotient, long[] remainder)
    {
        int i = ThreadIndex.X;
        quotient[i] = Math.DivRem(a[i], b[i], out long r);
        remainder[i] = r;
    }

    // A divisor that the range analysis proves neither 0 nor -1 calls the form without a check
    [GpuKernel]
    public static void DivRemConstantDivisorKernel(int[] a, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        quotient[i] = Math.DivRem(a[i], 7, out int r);
        remainder[i] = r;
    }

    // The remainder is written to an element, and to the dividend itself
    [GpuKernel]
    public static void DivRemIntoElementKernel(int[] a, int[] b, int[] quotient)
    {
        int i = ThreadIndex.X;
        quotient[i] = Math.DivRem(a[i], b[i], out a[i]);
    }

    [GpuKernel]
    public static void DivRemIntoOperandKernel(int[] a, int[] b, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        int x = a[i];
        quotient[i] = Math.DivRem(x, b[i], out x);
        remainder[i] = x;
    }

    // The arguments are evaluated in the order they are written, here b first and the element of the remainder last
    [GpuKernel]
    public static void DivRemEvaluationOrderKernel(int[] log, int[] result)
    {
        int tick = 0;
        result[1] = Math.DivRem(b: Tick(ref tick, 7, log), a: Tick(ref tick, 100, log), result: out result[Tick(ref tick, 2, log)]);
    }

    // The divisor is written first: the dividend is the argument of parameter a, not the first one written
    [GpuKernel]
    public static void DivRemNamedMinusOneKernel(int[] a, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        quotient[i] = Math.DivRem(b: -1, a: a[i], result: out int r);
        remainder[i] = r;
    }

    [GpuKernel]
    public static void DivRemNamedDivisorKernel(int[] divisor, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        quotient[i] = Math.DivRem(b: divisor[i], a: 7, result: out int r);
        remainder[i] = r;
    }

    [GpuDeviceFunction]
    private static int Tick(ref int tick, int tag, int[] log)
    {
        log[tick] = tag;
        tick++;
        return tag;
    }
}
