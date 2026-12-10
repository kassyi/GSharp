#nullable enable
using Kassyi.GSharp.Core;
using static System.Math;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// Kernels for <see cref="MathMethodGroupTests"/> that name the members without their type (<c>using static
/// System.Math</c>).
/// </summary>
public static partial class MathMethodGroupSimpleNameKernels
{
    [GpuKernel]
    public static void SignDoubleSimpleNameKernel(double[] value, int[] result)
    {
        int i = ThreadIndex.X;
        SignDoubleDelegate sign = Sign;
        result[i] = sign(value[i]);
    }

    [GpuKernel]
    public static void DivRemSimpleNameKernel(int[] a, int[] b, int[] quotient, int[] remainder)
    {
        int i = ThreadIndex.X;
        DivRemInt32Delegate divRem = DivRem;
        quotient[i] = divRem(a[i], b[i], out int r);
        remainder[i] = r;
    }
}
