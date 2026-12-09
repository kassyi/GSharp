#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels that compare empty arrays and assign one of them to a <c>ref</c> array: in C# the same object compares equal
/// and two different empty arrays do not, wherever each is held (an argument, a field of a struct argument, an element of
/// a struct array, a <c>Nullable</c>), and the caller gets the array the kernel assigned.
/// </summary>
public static partial class EmptyArrayIdentityDifferentialKernels
{
    /// <summary>Compares two array arguments, in a launch without a <c>ref</c> or <c>out</c> array.</summary>
    [GpuKernel]
    public static void CompareTwoKernel(int[]? x, int[]? y, int[] o)
    {
        o[0] = x == y ? 1 : 0;
    }

    /// <summary>
    /// Compares the argument with the arrays of the first two elements of a struct array, and the two of them.
    /// </summary>
    [GpuKernel]
    public static void CompareElementsKernel(int[] x, EmptyIdentityHolder[] hs, int[] o)
    {
        o[0] = x == hs[0].Items ? 1 : 0;
        o[1] = x == hs[1].Items ? 1 : 0;
        o[2] = hs[0].Items == hs[1].Items ? 1 : 0;
    }

    /// <summary>Compares the argument with the two private fields of a struct argument, and the two of them.</summary>
    [GpuKernel]
    public static void ComparePrivateKernel(int[] x, EmptyIdentityPrivateHolder h, int[] o)
    {
        o[0] = x == h.First ? 1 : 0;
        o[1] = x == h.Second ? 1 : 0;
        o[2] = h.First == h.Second ? 1 : 0;
    }

    /// <summary>Compares the argument with the arrays of two nested structs, and the two of them.</summary>
    [GpuKernel]
    public static void CompareNestedKernel(int[] x, EmptyIdentityOuter outer, int[] o)
    {
        o[0] = x == outer.Inner.Items ? 1 : 0;
        o[1] = x == outer.Second.Inner.Items ? 1 : 0;
        o[2] = outer.Inner.Items == outer.Second.Inner.Items ? 1 : 0;
    }

    /// <summary>
    /// Compares the argument with the array of a <c>Nullable</c> struct argument and with the array of a <c>Nullable</c>
    /// field, and the two of them.
    /// </summary>
    [GpuKernel]
    public static void CompareNullableKernel(int[] x, EmptyIdentityHolder? h, EmptyIdentityNullableHolder n, int[] o)
    {
        o[0] = h.HasValue && x == h.Value.Items ? 1 : 0;
        o[1] = n.Inner.HasValue && x == n.Inner.Value.Items ? 1 : 0;
        o[2] = h.HasValue && n.Inner.HasValue && h.Value.Items == n.Inner.Value.Items ? 1 : 0;
    }

    /// <summary>
    /// Assigns <paramref name="src"/> to <paramref name="target"/> beside a struct that holds two empty arrays (#2600,
    /// case 1).
    /// </summary>
    [GpuKernel]
    public static void AssignBesideHeldKernel(EmptyIdentityPair h, int[] src, ref int[] target, int[] o)
    {
        target = src;
        o[0] = h.A.Length;
    }

    /// <summary>
    /// Compares the <c>ref</c> array with the two arrays of a struct argument, and the two of them, in a launch with a
    /// <c>ref</c> array.
    /// </summary>
    [GpuKernel]
    public static void CompareRefWithPairKernel(ref int[] x, EmptyIdentityPair h, int[] o)
    {
        o[0] = x == h.A ? 1 : 0;
        o[1] = x == h.B ? 1 : 0;
        o[2] = h.A == h.B ? 1 : 0;
        if (o.Length > 100)
        {
            x = o;
        }
    }

    /// <summary>
    /// Compares the arrays of the first and the last element of a struct array, the argument with the last one and the
    /// two arguments, and assigns one of the arguments to the <c>ref</c> array: the empty arrays of a long struct array
    /// take every address below the null partition's end, so the arguments get theirs from a chunk.
    /// </summary>
    [GpuKernel]
    public static void ManyHeldKernel(EmptyIdentityHolder[] hs, int[] x, int[] y, int pick, ref int[] t, int[] o)
    {
        var last = hs.Length - 1;
        o[0] = hs[0].Items == hs[last].Items ? 1 : 0;
        o[1] = x == hs[last].Items ? 1 : 0;
        o[2] = x == y ? 1 : 0;
        o[3] = hs[last - 1].Items == hs[last].Items ? 1 : 0;
        t = pick != 0 ? y : x;
    }

    /// <summary>The <c>ref</c> array compared with the array of the first element of a struct array.</summary>
    [GpuKernel]
    public static void RefWithElementKernel(ref int[] a, EmptyIdentityHolder[] hs, int[] o)
    {
        o[0] = a == hs[0].Items ? 1 : 0;
        if (o.Length > 100)
        {
            a = o;
        }
    }

    /// <summary>The <c>ref</c> array compared with the private field of a struct argument.</summary>
    [GpuKernel]
    public static void RefWithPrivateKernel(ref int[] a, EmptyIdentityPrivateHolder h, int[] o)
    {
        o[0] = a == h.First ? 1 : 0;
        if (o.Length > 100)
        {
            a = o;
        }
    }

    /// <summary>The <c>ref</c> array compared with the array of a <c>Nullable</c> struct argument.</summary>
    [GpuKernel]
    public static void RefWithNullableKernel(ref int[] a, EmptyIdentityHolder? h, int[] o)
    {
        o[0] = h.HasValue && a == h.Value.Items ? 1 : 0;
        if (o.Length > 100)
        {
            a = o;
        }
    }

    /// <summary>Assigns the second array of a struct that only holds it to the <c>ref</c> array.</summary>
    [GpuKernel]
    public static void AssignHeldOnlyKernel(EmptyIdentityPair h, ref int[] t)
    {
        t = h.B;
    }

    /// <summary>Assigns the second array of a struct that only holds it to the <c>out</c> array.</summary>
    [GpuKernel]
    public static void AssignHeldOnlyOutKernel(EmptyIdentityPair h, out int[] t)
    {
        t = h.B;
    }

    /// <summary>Assigns the array of the last element of a struct array, which no argument is, to the <c>ref</c> array.</summary>
    [GpuKernel]
    public static void AssignLastHeldKernel(EmptyIdentityHolder[] hs, ref int[] t)
    {
        t = hs[hs.Length - 1].Items;
    }

    /// <summary>
    /// Gives the <c>ref</c> span the empty span argument, or the empty end of the array argument: 254 held empty arrays
    /// come first, so that the span argument takes the first address past the null partition.
    /// </summary>
    [GpuKernel]
    public static void AssignChunkBaseKernel(EmptyIdentityHolder[] hs, Span<int> arr, Span<int> e, int pick,
        ref Span<int> dst)
    {
        dst = pick != 0 ? e : arr.Slice(arr.Length, 0);
    }

    /// <summary>The <c>ref</c> span gets one of two spans.</summary>
    [GpuKernel]
    public static void ChooseSpanKernel(Span<int> first, Span<int> second, int useSecond, ref Span<int> dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>The <c>ref</c> memory gets one of two memories.</summary>
    [GpuKernel]
    public static void ChooseMemoryKernel(Memory<int>? first, Memory<int>? second, int useSecond, ref Memory<int>? dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>The <c>ref</c> segment gets one of two segments.</summary>
    [GpuKernel]
    public static void ChooseSegmentKernel(ArraySegment<int> first, ArraySegment<int> second, int useSecond,
        ref ArraySegment<int> dst)
    {
        dst = useSecond != 0 ? second : first;
    }
}

/// <summary>A struct that holds one array.</summary>
public struct EmptyIdentityHolder
{
    public int[] Items;
}

/// <summary>A struct that holds two arrays.</summary>
public struct EmptyIdentityPair
{
    public int[] A;
    public int[] B;
}

/// <summary>A struct that holds two arrays in private fields.</summary>
public struct EmptyIdentityPrivateHolder
{
    private readonly int[] _first;
    private readonly int[] _second;

    public EmptyIdentityPrivateHolder(int[] first, int[] second)
    {
        _first = first;
        _second = second;
    }

    public readonly int[] First => _first;

    public readonly int[] Second => _second;
}

/// <summary>A struct that holds an array in a field of a field.</summary>
public struct EmptyIdentityMiddle
{
    public EmptyIdentityHolder Inner;
}

/// <summary>A struct that holds arrays one and two structs deep.</summary>
public struct EmptyIdentityOuter
{
    public EmptyIdentityHolder Inner;
    public EmptyIdentityMiddle Second;
}

/// <summary>A struct that holds an array in a <c>Nullable</c> field.</summary>
public struct EmptyIdentityNullableHolder
{
    public EmptyIdentityHolder? Inner;
}
