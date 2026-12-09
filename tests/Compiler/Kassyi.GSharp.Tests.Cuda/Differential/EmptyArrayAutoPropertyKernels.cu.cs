#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cuda.Differential;

/// <summary>
/// Kernels over a struct that holds its arrays in auto-properties. Only the CUDA dialect builds the launcher of such a
/// struct: the CPU dialect passes the property by reference, which C# rejects (CS0206, #2617).
/// </summary>
public static partial class EmptyArrayAutoPropertyKernels
{
    /// <summary>Compares the <c>ref</c> array with the two arrays of the struct, and the two of them.</summary>
    [GpuKernel]
    public static void CompareAutoPropertyKernel(ref int[] x, EmptyAutoPropertyPair h, int[] o)
    {
        o[0] = x == h.A ? 1 : 0;
        o[1] = x == h.B ? 1 : 0;
        o[2] = h.A == h.B ? 1 : 0;
        if (o.Length > 100)
        {
            x = o;
        }
    }
}

/// <summary>A struct that holds two arrays in auto-properties.</summary>
public struct EmptyAutoPropertyPair
{
    public int[] A { get; set; }

    public int[] B { get; set; }
}
