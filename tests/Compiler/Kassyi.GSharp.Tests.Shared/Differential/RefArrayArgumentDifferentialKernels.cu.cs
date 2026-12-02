#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels with a <c>ref</c> or <c>out</c> array-like parameter: one that the kernel only reads and writes through
/// (passed as a value), and ones that the kernel assigns (passed through a slot that the launcher reads back and gives
/// the caller as C# assigns it: another argument, a slice, the parameter itself or <see langword="null"/>).
/// </summary>
public static partial class RefArrayArgumentDifferentialKernels
{
    /// <summary>Writes <c>7 + a.Length</c> into each element; never assigns <paramref name="a"/>.</summary>
    [GpuKernel]
    public static void FillKernel(ref int[] a)
    {
        int i = ThreadIndex.X;
        if (i < a.Length)
        {
            a[i] = 7 + a.Length;
        }
    }

    /// <summary>Every thread assigns <paramref name="other"/> to <paramref name="a"/>; thread 0 stores its length.</summary>
    [GpuKernel]
    public static void ReassignKernel(ref int[] a, int[] other, int[] o)
    {
        a = other;
        if (ThreadIndex.X == 0)
        {
            o[0] = a.Length;
        }
    }

    /// <summary>Assigns <see langword="null"/>.</summary>
    [GpuKernel]
    public static void AssignNullKernel(ref int[]? a)
    {
        a = null;
    }

    /// <summary>Assigns the parameter to itself through a local, then adds 1 to each element.</summary>
    [GpuKernel]
    public static void AssignSelfKernel(ref int[] a)
    {
        int[] same = a;
        a = same;
        int i = ThreadIndex.X;
        if (i < a.Length)
        {
            a[i] += 1;
        }
    }

    /// <summary>The <c>out</c> parameter gets <paramref name="src"/>.</summary>
    [GpuKernel]
    public static void PickKernel(int[] src, out int[] dst)
    {
        dst = src;
    }

    /// <summary>The <c>out</c> parameter gets one of two arguments, by a condition every thread shares.</summary>
    [GpuKernel]
    public static void ChooseKernel(int[] first, int[] second, int useSecond, out int[] dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>Narrows the span to its elements 1 and 2.</summary>
    [GpuKernel]
    public static void SliceKernel(ref Span<int> s)
    {
        s = s.Slice(1, 2);
    }

    /// <summary>Assigns <paramref name="other"/>, then every thread stops when <paramref name="fail"/> is not 0.</summary>
    [GpuKernel]
    public static void AssignThenStopKernel(ref int[] a, int[] other, int fail)
    {
        a = other;
        if (fail != 0)
        {
            throw new InvalidOperationException("assigned, then stopped");
        }
    }

    /// <summary>
    /// Assigns <paramref name="other"/> beside an <c>in</c> parameter that an element of <paramref name="other"/> may
    /// alias (the kernel takes it by address in one of its two CUDA entry points), and stores it.
    /// </summary>
    [GpuKernel]
    public static void ReassignBesideInKernel(ref int[] a, int[] other, in int k, int[] o)
    {
        a = other;
        if (ThreadIndex.X == 0)
        {
            o[0] = k + a.Length;
        }
    }

    /// <summary>Assigns an array that a struct argument holds, which the launchers do not find yet.</summary>
    [GpuKernel]
    public static void AssignHeldKernel(ref int[] a, RefArrayHolder holder)
    {
        a = holder.Items;
    }

    /// <summary><paramref name="mode"/> 0 assigns <see langword="null"/>, 1 elements 1 and 2 of <paramref name="other"/>.</summary>
    [GpuKernel]
    public static void NullableMemoryKernel(ref Memory<int>? m, Memory<int> other, int mode)
    {
        if (mode == 0)
        {
            m = null;
        }
        else
        {
            m = other.Slice(1, 2);
        }
    }

    /// <summary>Narrows the segment to its elements 1 and 2.</summary>
    [GpuKernel]
    public static void SegmentSliceKernel(ref ArraySegment<int> s)
    {
        s = s.Slice(1, 2);
    }

    /// <summary>The segment gets the whole of <paramref name="items"/>.</summary>
    [GpuKernel]
    public static void SegmentFromArrayKernel(ref ArraySegment<int> s, int[] items)
    {
        s = items;
    }
}

/// <summary>A struct argument that holds an array.</summary>
public struct RefArrayHolder
{
    public int[] Items;
}
