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
}
