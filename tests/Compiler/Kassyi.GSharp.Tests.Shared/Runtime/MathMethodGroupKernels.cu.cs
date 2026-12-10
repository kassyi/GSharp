#nullable enable
using System;
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>A delegate with an <c>out</c> argument, the form that <c>Math.DivRem(int, int, out int)</c> converts to.</summary>
public delegate int DivRemInt32Delegate(int dividend, int divisor, out int remainder);

/// <summary>A delegate with an <c>out</c> argument, the form that <c>Math.DivRem(long, long, out long)</c> converts to.</summary>
public delegate long DivRemInt64Delegate(long dividend, long divisor, out long remainder);

/// <summary>The delegate that <c>Math.Sign(double)</c> converts to.</summary>
public delegate int SignDoubleDelegate(double value);

/// <summary>The delegate that <c>Math.Sign(float)</c> converts to.</summary>
public delegate int SignSingleDelegate(float value);

/// <summary>Kernels for <see cref="MathMethodGroupTests"/>: each thread calls the members through delegates.</summary>
public static partial class MathMethodGroupKernels
{
    // Math.Sign(double) and double.Sign as method groups
    [GpuKernel]
    public static void SignDoubleGroupKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        SignDoubleDelegate viaMath = Math.Sign;
        SignDoubleDelegate viaDouble = double.Sign;
        result[i * 2] = viaMath(value[i]);
        result[i * 2 + 1] = viaDouble(value[i]);
    }

    // double.Sign converted to Func<double, int>, whose argument and result types differ
    [GpuKernel]
    public static void SignDoubleFuncKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        Func<double, int> sign = double.Sign;
        result[i] = sign(value[i]);
    }

    // Math.Sign(float), MathF.Sign and float.Sign as method groups
    [GpuKernel]
    public static void SignSingleGroupKernel(float[] value, int[] result)
    {
        int i = ThreadIndex.X;
        SignSingleDelegate viaMath = Math.Sign;
        SignSingleDelegate viaMathF = MathF.Sign;
        SignSingleDelegate viaFloat = float.Sign;
        result[i * 3] = viaMath(value[i]);
        result[i * 3 + 1] = viaMathF(value[i]);
        result[i * 3 + 2] = viaFloat(value[i]);
    }

    // The method group is the selector of a StackLinq stage
    [GpuKernel]
    public static void SignStackLinqKernel(double[] value, int[] result)
    {
        result[ThreadIndex.X] = value
            .AsStackEnumerable()
            .Select(Math.Sign)
            .Sum();
    }

    [GpuKernel]
    public static void DivRemInt32GroupKernel(int[] a, int[] b, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        DivRemInt32Delegate divRem = Math.DivRem;
        quotient[i] = divRem(a[i], b[i], out int r);
        remainder[i] = r;
    }

    [GpuKernel]
    public static void DivRemInt64GroupKernel(long[] a, long[] b, long[] quotient, long[] remainder)
    {
        int i = ThreadIndex.X;
        DivRemInt64Delegate divRem = Math.DivRem;
        quotient[i] = divRem(a[i], b[i], out long r);
        remainder[i] = r;
    }

    // A variable that holds a Math method group is assigned another one
    [GpuKernel]
    public static void SignReassignedGroupKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        Func<double, int> sign = double.Sign;
        sign = Math.Sign;
        sign = double.Sign;
        result[i] = sign(value[i]);
    }

    // Both arms of a conditional are Math method groups
    [GpuKernel]
    public static void SignConditionalGroupsKernel(double[] value, int[] flag, int[] result)
    {
        int i = ThreadIndex.X;
        Func<double, int> sign = flag[i] != 0 ? double.Sign : Math.Sign;
        result[i] = sign(value[i]);
    }

    // One arm is a Math method group and the other a method group of an ordinary device function
    [GpuKernel]
    public static void SignMixedGroupsKernel(double[] value, int[] flag, int[] result)
    {
        int i = ThreadIndex.X;
        Func<double, int> sign = flag[i] != 0 ? double.Sign : AlwaysMinusOne;
        result[i] = sign(value[i]);
    }

    [GpuDeviceFunction]
    private static int AlwaysMinusOne(double value) => -1;

    // The only use of the group is in a device function, which the managed path gives its own version for
    [GpuKernel]
    public static void DivRemGroupInDeviceFunctionKernel(int[] a, int[] b, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        quotient[i] = DivideThroughGroup(a[i], b[i], out int r);
        remainder[i] = r;
    }

    [GpuDeviceFunction]
    private static int DivideThroughGroup(int dividend, int divisor, out int remainder)
    {
        DivRemInt32Delegate divRem = Math.DivRem;
        return divRem(dividend, divisor, out remainder);
    }
}
