#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Kernels with a <c>ref</c> or <c>out</c> array-like parameter that stop with a run-time error, before or after they
/// assign it, and kernels that pick one of several empty arguments. In C# the parameter is an alias of the caller's
/// variable, so what the kernel assigned before it threw is what the caller's variable holds, and an <c>out</c> variable
/// that the kernel never assigned keeps its value.
/// </summary>
public static partial class RefArrayThrowDifferentialKernels
{
    /// <summary>Assigns <paramref name="src"/> to the <c>out</c> parameter, then stops.</summary>
    [GpuKernel]
    public static void OutThenThrowKernel(int[] src, out int[] dst)
    {
        dst = src;
        throw new InvalidOperationException("assigned, then threw");
    }

    /// <summary>
    /// Stops before it assigns the <c>out</c> parameter when <paramref name="fail"/> is not 0, otherwise assigns
    /// <paramref name="src"/>.
    /// </summary>
    [GpuKernel]
    public static void OutStopBeforeAssignKernel(int[] src, out int[] dst, int fail)
    {
        if (fail != 0)
        {
            throw new InvalidOperationException("stopped before assigning");
        }

        dst = src;
    }

    /// <summary>
    /// Stops before it assigns the nullable <c>out</c> parameter when <paramref name="fail"/> is positive, assigns
    /// <see langword="null"/> when it is negative, and a slice of <paramref name="other"/> when it is 0.
    /// </summary>
    [GpuKernel]
    public static void OutNullableStopBeforeAssignKernel(Memory<int> other, out Memory<int>? m, int fail)
    {
        if (fail > 0)
        {
            throw new InvalidOperationException("stopped before assigning");
        }

        // Not a conditional: `cond ? null : memory` converts null to a default Memory<int> through the array conversion,
        // which gives the nullable a value
        if (fail < 0)
        {
            m = null;
        }
        else
        {
            m = other.Slice(1, 2);
        }
    }

    /// <summary>
    /// Writes 99 into element 0 of the array that <paramref name="a"/> holds, assigns <paramref name="other"/> to it and
    /// stops (one thread).
    /// </summary>
    [GpuKernel]
    public static void WriteAssignThenThrowKernel(ref int[] a, int[] other)
    {
        a[0] = 99;
        a = other;
        throw new InvalidOperationException("written, assigned, then threw");
    }

    /// <summary>Assigns <see langword="null"/>, then stops.</summary>
    [GpuKernel]
    public static void AssignNullThenThrowKernel(ref int[]? a)
    {
        a = null;
        throw new InvalidOperationException("nulled, then threw");
    }

    /// <summary>Narrows the span to its elements 1 and 2, then stops.</summary>
    [GpuKernel]
    public static void SliceThenThrowKernel(ref Span<int> s)
    {
        s = s.Slice(1, 2);
        throw new InvalidOperationException("sliced, then threw");
    }

    /// <summary>
    /// <paramref name="mode"/> 0 assigns <see langword="null"/>, 1 elements 1 and 2 of <paramref name="other"/>, then
    /// stops.
    /// </summary>
    [GpuKernel]
    public static void NullableThenThrowKernel(ref Memory<int>? m, Memory<int> other, int mode)
    {
        if (mode == 0)
        {
            m = null;
        }
        else
        {
            m = other.Slice(1, 2);
        }

        throw new InvalidOperationException("assigned, then threw");
    }

    /// <summary>
    /// Every thread assigns <paramref name="other"/>; thread 5 stops. The value is the same in every thread, so the
    /// result does not depend on the order of the threads.
    /// </summary>
    [GpuKernel]
    public static void EveryThreadAssignsOneThreadStopsKernel(ref int[] a, int[] other)
    {
        a = other;
        if (ThreadIndex.X == 5)
        {
            throw new InvalidOperationException("thread 5 stopped");
        }
    }

    /// <summary>Assigns <paramref name="first"/> to <paramref name="a"/>, then stops.</summary>
    [GpuKernel]
    public static void AssignFirstThenThrowKernel(ref int[] a, ref int[] b, int[] first)
    {
        a = first;
        throw new InvalidOperationException("assigned, then threw");
    }

    /// <summary>
    /// Stores the length of <paramref name="source"/> (the same variable as <paramref name="destination"/> when the
    /// caller passed one), then stops before it assigns <paramref name="destination"/> when
    /// <paramref name="fail"/> is not 0.
    /// </summary>
    [GpuKernel]
    public static void OutBesideRefStopKernel(out int[] destination, ref int[] source, int[] o, int fail)
    {
        o[0] = source.Length;
        if (fail != 0)
        {
            throw new InvalidOperationException("stopped before assigning");
        }

        destination = source;
    }

    /// <summary>Assigns an array that a struct argument holds, then stops.</summary>
    [GpuKernel]
    public static void AssignHeldThenThrowKernel(ref int[] a, RefArrayHolder holder)
    {
        a = holder.Items;
        throw new InvalidOperationException("held array assigned, then threw");
    }

    /// <summary>Assigns an array that a struct argument holds to the <c>out</c> parameter, then stops.</summary>
    [GpuKernel]
    public static void OutHeldThenThrowKernel(out int[] dst, RefArrayHolder holder)
    {
        dst = holder.Items;
        throw new InvalidOperationException("held array assigned, then threw");
    }

    /// <summary>The <c>out</c> parameter gets one of three arguments, by a condition every thread shares.</summary>
    [GpuKernel]
    public static void ChooseOfThreeKernel(int[] first, int[] second, int[] third, int pick, out int[] dst)
    {
        dst = pick == 0 ? first : pick == 1 ? second : third;
    }

    /// <summary>The <c>out</c> parameter gets one of four arguments, by a condition every thread shares.</summary>
    [GpuKernel]
    public static void ChooseOfFourKernel(int[] first, int[] second, int[] third, int[] fourth, int pick,
        out int[] dst)
    {
        dst = pick == 0 ? first : pick == 1 ? second : pick == 2 ? third : fourth;
    }

    /// <summary>The nullable <c>ref</c> parameter gets one of two arguments or <see langword="null"/>.</summary>
    [GpuKernel]
    public static void ChooseNullableKernel(int[] first, int[] second, int pick, ref int[]? dst)
    {
        dst = pick == 0 ? first : pick == 1 ? second : null;
    }

    /// <summary>The <c>out</c> segment gets one of two segments.</summary>
    [GpuKernel]
    public static void ChooseSegmentKernel(ArraySegment<int> first, ArraySegment<int> second, int useSecond,
        out ArraySegment<int> dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>The nullable memory gets one of two memories.</summary>
    [GpuKernel]
    public static void ChooseMemoryKernel(Memory<int> first, Memory<int> second, int useSecond, ref Memory<int>? dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>The span gets its own empty tail (a slice of length 0 at the end of the array).</summary>
    [GpuKernel]
    public static void SliceTailKernel(ref Span<int> s)
    {
        s = s.Slice(s.Length, 0);
    }

    /// <summary>The segment gets its own empty tail (a slice of length 0 at the end of the array).</summary>
    [GpuKernel]
    public static void SegmentTailKernel(ref ArraySegment<int> s)
    {
        s = s.Slice(s.Count, 0);
    }

    /// <summary>
    /// Stores whether <paramref name="a"/> and <paramref name="b"/> are one array (<c>==</c> in o[0]); <paramref name="a"/> is a slot parameter because the kernel may assign it (never taken for the sizes the
    /// tests pass).
    /// </summary>
    [GpuKernel]
    public static void SameArrayKernel(ref int[] a, int[] b, int[] o)
    {
        o[0] = a == b ? 1 : 0;
        if (o.Length > 100)
        {
            a = null!;
        }
    }

    /// <summary>
    /// Stores what the device compares of three array arguments: the first with the third, the second with the third,
    /// the first with the second. Which of them are one array object is the caller's choice.
    /// </summary>
    [GpuKernel]
    public static void SameOfThreeKernel(ref int[] a, int[] b, int[] c, int[] o)
    {
        o[0] = a == c ? 1 : 0;
        o[1] = b == c ? 1 : 0;
        o[2] = a == b ? 1 : 0;
        if (o.Length > 100)
        {
            a = null!;
        }
    }

    /// <summary>
    /// Stores what the device compares of the <c>ref</c> array at ordinal 1, the array at ordinal 0 and the array that a
    /// struct argument holds: the ref array with the held one, the first with the held one, the first with the ref array.
    /// </summary>
    [GpuKernel]
    public static void SameHeldKernel(int[] first, ref int[] a, RefArrayHolder holder, int[] o)
    {
        o[0] = a == holder.Items ? 1 : 0;
        o[1] = first == holder.Items ? 1 : 0;
        o[2] = first == a ? 1 : 0;
        if (o.Length > 100)
        {
            a = null!;
        }
    }

    /// <summary>
    /// Stores what the device compares of the <c>ref</c> array at ordinal 0 and the array that a struct argument holds
    /// four structs deep.
    /// </summary>
    [GpuKernel]
    public static void SameDeepKernel(ref int[] a, RefArrayDeep4 deep, int[] o)
    {
        o[0] = a == deep.A.B.C.Items ? 1 : 0;
        if (o.Length > 100)
        {
            a = null!;
        }
    }

    /// <summary>
    /// Stores what the device compares of the <c>ref</c> array at ordinal 1, the array at ordinal 0 and the array that a
    /// struct argument holds in a <c>Nullable</c> field: the ref array with the held one, the first with the held one, the
    /// first with the ref array, and whether the field has a value.
    /// </summary>
    [GpuKernel]
    public static void SameHeldNullableKernel(int[] first, ref int[] a, RefArrayNullableHolder holder, int[] o)
    {
        o[3] = holder.Inner.HasValue ? 1 : 0;
        o[0] = holder.Inner.HasValue && a == holder.Inner.Value.Items ? 1 : 0;
        o[1] = holder.Inner.HasValue && first == holder.Inner.Value.Items ? 1 : 0;
        o[2] = first == a ? 1 : 0;
        if (o.Length > 100)
        {
            a = null!;
        }
    }

    /// <summary>
    /// Assigns no value to the nullable <c>out</c> parameter in the forms other than a literal <see langword="null"/>:
    /// <paramref name="mode"/> 0 <c>default</c>, 1 a conditional that produces <see langword="null"/>, 2 a conditional
    /// that produces <paramref name="other"/>.
    /// </summary>
    [GpuKernel]
    public static void OutNullableFormsKernel(Memory<int> other, out Memory<int>? m, int mode)
    {
        if (mode == 0)
        {
            m = default;
        }
        else if (mode == 1)
        {
            m = mode == 1 ? null : (Memory<int>?)other;
        }
        else
        {
            m = mode == 2 ? (Memory<int>?)other : null;
        }
    }

    /// <summary>Gives the nullable <c>out</c> parameter no value through the <c>out</c> argument of a device function.</summary>
    [GpuKernel]
    public static void OutNullableThroughFunctionKernel(out Memory<int>? m)
    {
        ClearNullable(out m);
    }

    [GpuDeviceFunction]
    private static void ClearNullable(out Memory<int>? m)
    {
        m = null;
    }

    /// <summary>The <c>ref</c> span gets one of two spans.</summary>
    [GpuKernel]
    public static void ChooseSpanKernel(Span<int> first, Span<int> second, int useSecond, ref Span<int> dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>The nullable memory gets one of two nullable memories.</summary>
    [GpuKernel]
    public static void ChooseOfNullableMemoriesKernel(Memory<int>? first, Memory<int>? second, int useSecond,
        ref Memory<int>? dst)
    {
        dst = useSecond != 0 ? second : first;
    }

    /// <summary>
    /// Assigns <paramref name="source"/> to <paramref name="a"/>, then stops when <paramref name="fail"/> is not 0, before
    /// it assigns <paramref name="b"/>; the caller may pass one variable for both.
    /// </summary>
    [GpuKernel]
    public static void TwoOutKernel(int[] source, out int[] a, out int[] b, int fail)
    {
        a = source;
        if (fail != 0)
        {
            throw new InvalidOperationException("assigned a, then threw");
        }

        b = source;
    }

    /// <summary>
    /// Stores what the device compares of the <c>ref</c> array and the array that a <c>Nullable</c> struct argument
    /// holds.
    /// </summary>
    [GpuKernel]
    public static void SameNullableHolderKernel(ref int[] a, RefArrayHolder? holder, int[] o)
    {
        o[0] = holder.HasValue && a == holder.Value.Items ? 1 : 0;
        if (o.Length > 100)
        {
            a = null!;
        }
    }
}

/// <summary>The innermost of a struct that holds an array four structs deep.</summary>
public struct RefArrayDeep1
{
    public int[] Items;
}

/// <summary>Holds <see cref="RefArrayDeep1"/>.</summary>
public struct RefArrayDeep2
{
    public RefArrayDeep1 C;
}

/// <summary>Holds <see cref="RefArrayDeep2"/>.</summary>
public struct RefArrayDeep3
{
    public RefArrayDeep2 B;
}

/// <summary>Holds <see cref="RefArrayDeep3"/>: the array is at <c>A.B.C.Items</c>.</summary>
public struct RefArrayDeep4
{
    public RefArrayDeep3 A;
}

/// <summary>A struct that holds an array in a <c>Nullable</c> struct field.</summary>
public struct RefArrayNullableHolder
{
    public RefArrayHolder? Inner;
}
