#nullable enable
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Tests.DeviceLibrary;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct whose computed property converts through a ref struct of another assembly.</summary>
public struct RefScaledHolder
{
    public int V;

    public int Converted
    {
        get
        {
            LibRefScaled s = V;
            return s.V;
        }
    }
}

/// <summary>A struct whose constructor converts through a ref struct of another assembly.</summary>
public struct RefScaledBuilt
{
    public int W;

    public RefScaledBuilt(int v)
    {
        LibRefScaled s = v;
        W = s.V;
    }
}

public static partial class CrossAssemblyDifferentialKernels
{
    public static readonly string[] RefStructConversionColumns =
    [
        "implicit_body",
        "explicit_body",
        "getter_body",
        "constructor_body",
    ];

    [GpuKernel]
    public static void CrossAssemblyRefStructConversionKernel(int[] xs, int[] ys, int[] r)
    {
        int tid = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (tid >= xs.Length)
        {
            return;
        }

        int x = xs[tid] & 0x3FF;
        int y = ys[tid] & 0x3FF;
        int o = tid * 4;

        LibRefScaled s = x;
        r[o + 0] = s.V;
        r[o + 1] = (int)s;

        var holder = new RefScaledHolder { V = x };
        r[o + 2] = holder.Converted;

        var built = new RefScaledBuilt(y);
        r[o + 3] = built.W;
    }
}
