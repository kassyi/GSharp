#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// Kernels for <see cref="MathMagnitudeTests"/>: each thread applies <c>MaxMagnitude</c>, <c>MinMagnitude</c> and
/// <c>CopySign</c> (the <c>Math</c> / <c>MathF</c> form and the generic-math form) to one pair, and <c>ILogB</c> to one
/// value.
/// </summary>
public static partial class MathMagnitudeKernels
{
    [GpuKernel]
    public static void DoubleMagnitudeKernel(double[] left, double[] right, double[] result)
    {
        int i = ThreadIndex.X;
        int row = i * 6;
        result[row] = Math.MaxMagnitude(left[i], right[i]);
        result[row + 1] = Math.MinMagnitude(left[i], right[i]);
        result[row + 2] = double.MaxMagnitude(left[i], right[i]);
        result[row + 3] = double.MinMagnitude(left[i], right[i]);
        result[row + 4] = Math.CopySign(left[i], right[i]);
        result[row + 5] = double.CopySign(left[i], right[i]);
    }

    [GpuKernel]
    public static void SingleMagnitudeKernel(float[] left, float[] right, float[] result)
    {
        int i = ThreadIndex.X;
        int row = i * 6;
        result[row] = MathF.MaxMagnitude(left[i], right[i]);
        result[row + 1] = MathF.MinMagnitude(left[i], right[i]);
        result[row + 2] = float.MaxMagnitude(left[i], right[i]);
        result[row + 3] = float.MinMagnitude(left[i], right[i]);
        result[row + 4] = MathF.CopySign(left[i], right[i]);
        result[row + 5] = float.CopySign(left[i], right[i]);
    }

    [GpuKernel]
    public static void DoubleILogBKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        result[i * 2] = Math.ILogB(value[i]);
        result[i * 2 + 1] = double.ILogB(value[i]);
    }

    [GpuKernel]
    public static void SingleILogBKernel(float[] value, int[] result)
    {
        int i = ThreadIndex.X;
        result[i * 2] = MathF.ILogB(value[i]);
        result[i * 2 + 1] = float.ILogB(value[i]);
    }
}
