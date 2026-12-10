#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>Kernels for <see cref="MathSignFloatTests"/>: each thread takes the sign of one value in every form.</summary>
public static partial class MathSignFloatKernels
{
    [GpuKernel]
    public static void SignDoubleKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        result[i * 2] = Math.Sign(value[i]);
        result[i * 2 + 1] = double.Sign(value[i]);
    }

    [GpuKernel]
    public static void SignSingleKernel(float[] value, int[] result)
    {
        int i = ThreadIndex.X;
        result[i * 3] = Math.Sign(value[i]);
        result[i * 3 + 1] = MathF.Sign(value[i]);
        result[i * 3 + 2] = float.Sign(value[i]);
    }

    // A device function has no error site table: the message names the place
    [GpuKernel]
    public static void SignInDeviceFunctionKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        result[i] = SignOf(value[i]);
    }

    [GpuDeviceFunction]
    private static int SignOf(double x) => Math.Sign(x);
}
