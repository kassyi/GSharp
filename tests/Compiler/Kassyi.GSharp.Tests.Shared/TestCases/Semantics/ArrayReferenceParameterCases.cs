#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace ArrayReferences;

// Kernels whose ref / out array parameters the kernel may or may not assign, for ArrayReferenceParameters
public static class Kernels
{
    // A local function's own parameter of the same name is another variable: the kernel never assigns data
    [GpuKernel]
    public static void ShadowedByLocalFunction(ref int[] data, int[] source)
    {
        Reset(source, source);
        data[0] = 1;

        static void Reset(int[] data, int[] source)
        {
            data = source;
        }
    }

    // A lambda's own parameter of the same name is another variable as well
    [GpuKernel]
    public static void ShadowedByLambda(ref int[] data, int[] source)
    {
        Action<int[]> reset = data => { data = source; };
        reset(source);
        data[0] = 1;
    }

    // A local function without a parameter of that name assigns the kernel's parameter
    [GpuKernel]
    public static void AssignedInLocalFunction(ref int[] data, int[] source)
    {
        Reset();

        void Reset()
        {
            data = source;
        }
    }

    // The null-forgiving operator leaves the target the variable (C# rejects it on the left of a simple assignment,
    // CS8598, but takes it in a deconstruction, a ref or out argument and a ref expression)
    [GpuKernel]
    public static void SuppressedDeconstruction(ref int[]? data, int[] source, int[] other)
    {
        (data!, other) = (source, source);
    }

    [GpuKernel]
    public static void SuppressedRefArgument(ref int[]? data, int[] source)
    {
        Assign(ref data!, source);
    }

    [GpuKernel]
    public static void SuppressedOutArgument(ref int[]? data, int[] source)
    {
        Replace(out data!, source);
    }

    [GpuKernel]
    public static void SuppressedRefLocal(ref int[]? data, int[] source)
    {
        ref int[]? alias = ref (data!);
        alias = source;
    }

    private static void Assign(ref int[]? target, int[] value)
    {
        target = value;
    }

    private static void Replace(out int[]? target, int[] value)
    {
        target = value;
    }

    // One caller variable may be passed for both: read sees what the kernel assigns to assigned
    [GpuKernel]
    public static void ReadBesideAssigned(ref int[] read, ref int[] assigned, int[] source, int[] output)
    {
        assigned = source;
        output[0] = read[0];
    }

    [GpuKernel]
    public static void ReadBesideOut(ref int[] read, out int[] assigned, int[] source, int[] output)
    {
        assigned = source;
        output[0] = read[0];
    }

    // A variable of another type cannot be passed for both
    [GpuKernel]
    public static void ReadBesideOtherType(ref int[] read, ref float[] assigned, float[] source, int[] output)
    {
        assigned = source;
        output[0] = read[0];
    }

    // Neither is assigned, so neither can see an assignment through the other
    [GpuKernel]
    public static void TwoRead(ref int[] first, ref int[] second)
    {
        first[0] = second[0];
    }
}
