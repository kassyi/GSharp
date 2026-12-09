using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Diagnostics;

public static partial class MathMemberKernels
{
    // Every overload and generic-math alias that the dialect maps: no GSH0109
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MappedBigMulKernel(int[] a, uint[] b, long[] wide, ulong[] unsignedWide)
    {
        int i = ThreadIndex.X;
        wide[i] = Math.BigMul(a[i], a[i]) + int.BigMul(a[i], a[i]);
        unsignedWide[i] = Math.BigMul(b[i], b[i]) + uint.BigMul(b[i], b[i]);
        wide[i] += Math.BigMul(wide[i], wide[i], out long low);
        wide[i] += low;
        unsignedWide[i] += Math.BigMul(unsignedWide[i], unsignedWide[i], out ulong unsignedLow);
        unsignedWide[i] += unsignedLow;
        nint nativeHigh = nint.BigMul((nint)wide[i], (nint)wide[i], out nint nativeLow);
        wide[i] += nativeHigh + nativeLow;
        nuint unsignedNativeHigh = nuint.BigMul((nuint)wide[i], (nuint)wide[i], out nuint unsignedNativeLow);
        unsignedWide[i] += unsignedNativeHigh + unsignedNativeLow;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void MappedFloatingPointKernel(double[] x, float[] y, int[] exponents)
    {
        int i = ThreadIndex.X;
        x[i] = Math.MaxMagnitude(x[i], x[i]) + Math.MinMagnitude(x[i], x[i]) + Math.CopySign(x[i], x[i]);
        x[i] += double.MaxMagnitude(x[i], x[i]) + double.MinMagnitude(x[i], x[i]) + double.CopySign(x[i], x[i]);
        y[i] = MathF.MaxMagnitude(y[i], y[i]) + MathF.MinMagnitude(y[i], y[i]) + MathF.CopySign(y[i], y[i]);
        y[i] += float.MaxMagnitude(y[i], y[i]) + float.MinMagnitude(y[i], y[i]) + float.CopySign(y[i], y[i]);
        exponents[i] = Math.ILogB(x[i]) + double.ILogB(x[i]) + MathF.ILogB(y[i]) + float.ILogB(y[i]);
    }

    // BigMul that returns Int128 / UInt128 has no device type: GSH0109, one per call
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void Int128BigMulKernel(long[] a, ulong[] b, long[] result)
    {
        int i = ThreadIndex.X;
        Int128 wide = Math.BigMul(a[i], a[i]);
        UInt128 unsignedWide = Math.BigMul(b[i], b[i]);
        result[i] = (long)wide + (long)unsignedWide;
    }
}
