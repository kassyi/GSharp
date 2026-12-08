#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential kernels for C# forms that the C++ output has to write by its own rule: a pointer in a switch
/// expression.
/// </summary>
public static unsafe partial class CSharpFormsConstantDifferentialKernels
{
    public static readonly string[] PointerSwitchColumns = ["null_arm", "discard_arm"];

    [GpuDeviceFunction]
    public static int PointerSwitch(int v)
    {
        int local = v;
        int* p = (v & 1) == 0 ? null : &local;
        return p switch
        {
            null => 100,
            _ => 200 + *p
        };
    }

    /// <summary>A switch expression on a pointer matches its <c>null</c> arm only for a null pointer.</summary>
    [GpuKernel]
    public static void PointerSwitchKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int x = a[t] & 255;
        int col = t * 2;
        dst[col + 0] = PointerSwitch(x);
        dst[col + 1] = PointerSwitch(x + 1);
    }
}
