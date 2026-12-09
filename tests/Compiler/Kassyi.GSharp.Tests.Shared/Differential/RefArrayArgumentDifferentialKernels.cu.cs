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

    /// <summary>Assigns <paramref name="other"/> to <paramref name="a"/> and stores its length (one thread).</summary>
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

    /// <summary>Assigns the parameter to itself through a local, then adds 1 to each element (one thread).</summary>
    [GpuKernel]
    public static void AssignSelfKernel(ref int[] a)
    {
        int[] same = a;
        a = same;
        for (int i = 0; i < a.Length; i++)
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

    /// <summary>
    /// Assigns <paramref name="first"/> to <paramref name="a"/>, then <paramref name="second"/> to <paramref name="b"/>,
    /// and stores <c>a[0]</c>: one caller variable passed for both makes it <c>second[0]</c>.
    /// </summary>
    [GpuKernel]
    public static void AssignBothKernel(ref int[] a, ref int[] b, int[] first, int[] second, int[] observed)
    {
        a = first;
        b = second;
        observed[0] = a[0];
    }

    /// <summary>
    /// Assigns <paramref name="source"/> to <paramref name="b"/> and stores <c>a[0]</c>, which is <c>source[0]</c> when
    /// the caller passes one variable for both.
    /// </summary>
    [GpuKernel]
    public static void ReadAfterAssignKernel(ref int[] a, ref int[] b, int[] source, int[] output)
    {
        b = source;
        output[0] = a[0];
    }

    /// <summary>
    /// The <c>out</c> parameter gets <paramref name="source"/>, which still holds the caller's array when the caller
    /// passes one variable for both.
    /// </summary>
    [GpuKernel]
    public static void OutFromRefKernel(out int[] destination, ref int[] source)
    {
        destination = source;
    }

    /// <summary>Writes element 0 through <paramref name="a"/>, which it never assigns, and element 1 through <paramref name="o"/>.</summary>
    [GpuKernel]
    public static void WriteThroughRefKernel(ref int[] a, int[] o)
    {
        a[0] = 5;
        o[1] = 6;
    }

    /// <summary>
    /// Assigns <paramref name="source"/> to <paramref name="a"/> and stores <c>k[0]</c>. The launchers take
    /// <paramref name="k"/> by value, so <c>k[0]</c> reads the array that the caller passed, not the assignment.
    /// </summary>
    [GpuKernel]
    public static void InBesideAssignedKernel(ref int[] a, in int[] k, int[] source, int[] o)
    {
        a = source;
        o[0] = k[0];
    }

    /// <summary>The <see cref="InBesideAssignedKernel"/> shape with a <c>ref readonly</c> parameter.</summary>
    [GpuKernel]
    public static void RefReadOnlyBesideAssignedKernel(ref int[] a, ref readonly int[] k, int[] source, int[] o)
    {
        a = source;
        o[0] = k[0];
    }

    /// <summary>
    /// Thread 0 narrows the span to the elements from <paramref name="start"/>; no other thread reads or assigns it.
    /// </summary>
    [GpuKernel]
    public static void OneThreadSliceKernel(ref Span<int> s, int start)
    {
        if (ThreadIndex.X == 0)
        {
            s = s.Slice(start);
        }
    }

    /// <summary>Narrows the read-only span to its elements 1 and 2.</summary>
    [GpuKernel]
    public static void ReadOnlySliceKernel(ref ReadOnlySpan<int> s)
    {
        s = s.Slice(1, 2);
    }

    /// <summary>The <c>out</c> span gets the elements 1 and 2 of <paramref name="src"/>.</summary>
    [GpuKernel]
    public static void OutSliceKernel(int[] src, out Span<int> s)
    {
        s = src;
        s = s.Slice(1, 2);
    }

    /// <summary>Sets the span to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void AssignDefaultKernel(ref Span<int> s)
    {
        s = default;
    }

    /// <summary>
    /// Thread 0 narrows the span before the barrier, then every thread stores the length it reads after the barrier;
    /// the barrier orders the assignment before the reads.
    /// </summary>
    [GpuKernel]
    public static void BarrierReadKernel(ref Span<int> s, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            s = s.Slice(1);
        }

        Gpu.SyncThreads();
        o[ThreadIndex.X] = s.Length;
    }

    /// <summary>
    /// Narrows the span to its elements 1 and 2, then stores into <c>o[at]</c>, which is out of range when
    /// <paramref name="at"/> is past the end of <paramref name="o"/>. Meant for one thread.
    /// </summary>
    [GpuKernel]
    public static void AssignThenFailKernel(ref Span<int> s, int[] o, int at)
    {
        s = s.Slice(1, 2);
        o[at] = 1;
    }

    /// <summary>Writes through the span and never assigns it; the caller keeps its span.</summary>
    [GpuKernel]
    public static void RefSpanWriteKernel(ref Span<int> s)
    {
        int i = ThreadIndex.X;
        if (i < s.Length)
        {
            s[i] = 7 + s.Length;
        }
    }

    /// <summary>Adds 10 to the element of each thread through an <c>in</c> span.</summary>
    [GpuKernel]
    public static void InAddKernel(in Span<int> s)
    {
        s[ThreadIndex.X] += 10;
    }

    /// <summary>Narrows both spans by one element and stores <c>s[0]</c>.</summary>
    [GpuKernel]
    public static void TwoSpansKernel(ref Span<int> s, ref Span<int> t, int[] o)
    {
        s = s.Slice(1);
        t = t.Slice(1);
        o[0] = s[0];
    }

    /// <summary>
    /// Assigns three parameters of different types; their pointer launcher takes one <c>GSharpArrayProxy</c> type for
    /// all three.
    /// </summary>
    [GpuKernel]
    public static void AssignThreeTypesKernel(ref int[] a, ref Span<int> b, ref float[] c, int[] first, int[] second,
        float[] third, int[] observed)
    {
        a = first;
        b = second;
        c = third;
        observed[0] = a[0];
    }

    /// <summary>
    /// Assigns an <c>out</c> array, a <c>ReadOnlySpan</c> and two <c>Nullable</c> memories; the pointer launcher takes
    /// <c>GSharpArrayProxy</c> for the first two and <c>GSharpArrayProxy?</c> for the last two.
    /// </summary>
    [GpuKernel]
    public static void AssignMixedKindsKernel(out int[] a, ref ReadOnlySpan<int> b, ref Memory<int>? c,
        ref Memory<float>? d, int[] first, int[] second, float[] third)
    {
        a = first;
        b = second;
        c = first;
        d = third;
    }

    /// <summary>Assigns two arrays whose element types share their short name.</summary>
    [GpuKernel]
    public static void AssignTwoItemsKernel(ref FirstScope.Item[] a, ref SecondScope.Item[] b, FirstScope.Item[] first,
        SecondScope.Item[] second)
    {
        a = first;
        b = second;
    }

    /// <summary>The <c>out</c> parameter gets <paramref name="source"/>; its element 0 is then incremented.</summary>
    [GpuKernel]
    public static void OutFromRefIncrementKernel(out int[] destination, ref int[] source)
    {
        destination = source;
        destination[0] += 1;
    }

    /// <summary>
    /// Assigns <paramref name="other"/> to the <c>out</c> parameter, then stores <c>source[0]</c>, which is
    /// <c>other[0]</c> when the caller passes one variable for both.
    /// </summary>
    [GpuKernel]
    public static void OutThenReadKernel(out int[] destination, ref int[] source, int[] other, int[] o)
    {
        destination = other;
        o[0] = source[0];
    }

    /// <summary>
    /// Assigns <paramref name="other"/> through the null-forgiving operator, in a deconstruction that also stores 1 in
    /// <c>o[0]</c>.
    /// </summary>
    [GpuKernel]
    public static void SuppressedAssignKernel(ref int[]? a, int[] other, int[] o)
    {
        (a!, o[0]) = (other, 1);
    }
}

/// <summary>Holds an <c>Item</c> whose short name <see cref="SecondScope"/> shares.</summary>
public static class FirstScope
{
    /// <summary>An element type.</summary>
    public struct Item
    {
        public int Value;
    }
}

/// <summary>Holds an <c>Item</c> whose short name <see cref="FirstScope"/> shares.</summary>
public static class SecondScope
{
    /// <summary>Another element type of the same short name.</summary>
    public struct Item
    {
        public int Value;
    }
}

/// <summary>A struct argument that holds an array.</summary>
public struct RefArrayHolder
{
    public int[] Items;
}
