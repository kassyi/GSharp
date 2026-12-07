#nullable enable
using System.Numerics;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct with a named tuple field, which the launchers carry with the tuple in it.</summary>
public struct TupleHolder
{
    public (int A, long B) T;
    public int Tag;
}

/// <summary>
/// Kernels that take <see cref="System.ValueTuple"/> values: by value, by reference, in an array, inside a struct and
/// passed on to a device function. Each writes what it reads into <c>o</c>, so a path that moves an element shows it.
/// </summary>
public static partial class TupleArgumentDifferentialKernels
{
    [GpuKernel]
    public static void TupleKernel((int, int) pair, int[] o)
    {
        o[0] = pair.Item1;
        o[1] = pair.Item2;
    }

    [GpuKernel]
    public static void NamedTupleKernel((int A, int B) pair, int[] o)
    {
        o[0] = pair.A;
        o[1] = pair.B;
    }

    // The CLR lays out (byte, long, short) in its own order (LayoutKind.Auto); the device keeps the declaration order
    [GpuKernel]
    public static void ReorderedKernel((byte Small, long Large, short Middle) t, long[] o)
    {
        o[0] = t.Small;
        o[1] = t.Large;
        o[2] = t.Middle;
    }

    // Item8 and Item9 are Rest.Item1 and Rest.Item2
    [GpuKernel]
    public static void NineKernel((int, int, int, int, int, int, int, int, int) t, int[] o)
    {
        o[0] = t.Item1;
        o[1] = t.Item7;
        o[2] = t.Item8;
        o[3] = t.Item9;
    }

    [GpuKernel]
    public static void ArrayKernel((int Key, long Value)[] a)
    {
        int i = ThreadIndex.X;
        if (i < a.Length)
        {
            a[i].Value = a[i].Value * 2 + a[i].Key;
            a[i].Key = -a[i].Key;
        }
    }

    [GpuKernel]
    public static void RefKernel(ref (int X, int Y) p)
    {
        if (ThreadIndex.X == 0)
        {
            p.X = p.X * 10 + p.Y;
            p.Y = p.Y - p.X;
        }
    }

    [GpuKernel]
    public static void VectorKernel((int Id, Vector3 Position) t, float[] o)
    {
        o[0] = t.Id;
        o[1] = t.Position.X;
        o[2] = t.Position.Y;
        o[3] = t.Position.Z;
    }

    [GpuKernel]
    public static void ArrayElementKernel((int Scale, int[] Items) t)
    {
        int i = ThreadIndex.X;
        if (i < t.Items.Length)
        {
            t.Items[i] = t.Items[i] * t.Scale;
        }
    }

    [GpuKernel]
    public static void HolderKernel(TupleHolder h, long[] o)
    {
        o[0] = h.T.A;
        o[1] = h.T.B;
        o[2] = h.Tag;
    }

    [GpuKernel]
    public static void DeviceFunctionKernel((int A, int B) pair, int[] o)
    {
        o[0] = Difference(pair);
    }

    [GpuDeviceFunction]
    public static int Difference((int A, int B) pair) => pair.A - pair.B;
}
