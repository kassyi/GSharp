#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels of <see cref="MathMagnitudeDifferentialTests"/>: <c>MaxMagnitude</c>, <c>MinMagnitude</c> and <c>CopySign</c>
/// of a pair, and <c>ILogB</c> of a value, one row per thread.
/// </summary>
public static partial class MathMagnitudeDifferentialKernels
{
    [GpuKernel]
    public static void DoubleMagnitudeKernel(double[] a, double[] b, double[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 3;
        dst[col] = Math.MaxMagnitude(a[t], b[t]);
        dst[col + 1] = Math.MinMagnitude(a[t], b[t]);
        dst[col + 2] = Math.CopySign(a[t], b[t]);
    }

    [GpuKernel]
    public static void SingleMagnitudeKernel(float[] a, float[] b, float[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 3;
        dst[col] = MathF.MaxMagnitude(a[t], b[t]);
        dst[col + 1] = MathF.MinMagnitude(a[t], b[t]);
        dst[col + 2] = MathF.CopySign(a[t], b[t]);
    }

    [GpuKernel]
    public static void ILogBKernel(double[] d, float[] f, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int col = t * 2;
        dst[col] = Math.ILogB(d[t]);
        dst[col + 1] = MathF.ILogB(f[t]);
    }
}
