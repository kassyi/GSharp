#nullable enable
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct whose host and device layouts are the same, passed by reference twice.</summary>
public struct DiffOverlapPoint
{
    public int X;
    public int Y;
}

/// <summary>
/// Kernels that receive overlapping memory through two or more parameters: slices of one array, a span and its array, a
/// <c>ref</c> to an element and its array, views of one array with different element types, one variable twice.
/// Each one writes through one parameter and reads through another, so a launcher that copies the parameters apart
/// gives a different value.
/// </summary>
public static partial class MarshalingOverlapDifferentialKernels
{
    [GpuKernel]
    public static void SpanAndReadOnlySpanKernel(Span<int> written, ReadOnlySpan<int> read, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written[0] += 10;
            observed[0] = read[0];
        }
    }

    [GpuKernel]
    public static void RefElementAndArrayKernel(ref int element, int[] array, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            element += 10;
            observed[0] = array[0];
            array[0] += 100;
            observed[1] = element;
        }
    }

    [GpuKernel]
    public static void InSpanAndSpanKernel([In] Span<int> readOnly, Span<int> written, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            written[0] += 10;
            observed[0] = readOnly[1];
        }
    }

    [GpuKernel]
    public static void TwoInSpansKernel([In] Span<int> first, [In] Span<int> second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first[1] += 10;
            observed[0] = second[0];
        }
    }

    [GpuKernel]
    public static void InSpanAndOutArrayKernel([In] Span<int> readOnly, [Out] int[] written, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = readOnly[0];
            written[1] = 77;
            observed[1] = readOnly[1];
        }
    }

    [GpuKernel]
    public static void ArrayAndSliceKernel(int[] array, Span<int> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0] += 10;
            observed[0] = array[1];
            array[2] += 100;
            observed[1] = slice[1];
        }
    }

    [GpuKernel]
    public static void ThreeChainedSlicesKernel(Span<int> a, Span<int> b, Span<int> c, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[2] += 10;
            observed[0] = b[0];
            b[2] += 100;
            observed[1] = c[0];
            c[2] += 1000;
        }
    }

    [GpuKernel]
    public static void MemoryAndSegmentKernel(Memory<int> memory, ArraySegment<int> segment, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            memory.Span[1] += 10;
            observed[0] = segment[0];
            segment[1] += 100;
            observed[1] = memory.Span[2];
        }
    }

    [GpuKernel]
    public static void IntAndLongViewsKernel(Span<int> ints, Span<long> longs, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            ints[2] += 5;
            observed[0] = longs[0];
            longs[1] += 1L << 32;
            observed[1] = ints[5];
        }
    }

    // The caller's variable is read through the ref before the kernel assigns the out, as C# reads it
    [GpuKernel]
    public static void OutAndRefOneVariableKernel(out int first, ref int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = second;
        }

        first = 7;
        if (ThreadIndex.X == 0)
        {
            observed[1] = second;
        }
    }

    [GpuKernel]
    public static void TwoRefStructsKernel(
        ref DiffOverlapPoint first,
        ref DiffOverlapPoint second,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first.X += 10;
            second.Y += first.X;
            observed[0] = first.Y;
        }
    }

    [GpuKernel]
    public static void AdjacentSlicesKernel(Span<int> left, Span<int> right, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            left[1] += 10;
            right[0] += 100;
            observed[0] = left[1];
            observed[1] = right[0];
        }
    }

    // --- [In] holders that share one array (#985): a write through one is seen through the other ---
    [GpuKernel]
    public static void InArrayAndInFieldKernel([In] int[] array, [In] DiffDeepBag[] bags, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            array[0] = 7;
            observed[0] = bags[0].Data[0];
        }
    }

    [GpuKernel]
    public static void TwoInFieldsKernel([In] DiffArrayPair[] pairs, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            pairs[0].First[0] = 9;
            observed[0] = pairs[0].Second[0];
        }
    }

    [GpuKernel]
    public static void InArrayAndReadOnlySpanFieldKernel(
        [In] int[] array,
        ReadOnlySpan<DiffDeepBag> bags,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            array[0] = 7;
            observed[0] = bags[0].Data[0];
        }
    }

    // --- [In] views of different element types: the CPU copy is shared bytes, as the device region is ---
    [GpuKernel]
    public static void InIntAndLongViewsKernel([In] Span<int> ints, [In] Span<long> longs, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            ints[2] += 8;
            longs[1] += 1L << 32;
            observed[0] = longs[0];
            observed[1] = ints[5];
        }
    }

    // --- [In] holders of different element types beside an [In] array: the CPU views the array's copy ---
    [GpuKernel]
    public static void InArrayAndLongMemoryKernel([In] int[] ints, [In] Memory<long> longs, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            ints[2] += 8;
            longs.Span[1] += 1L << 32;
            observed[0] = longs.Span[0];
            observed[1] = ints[5];
        }
    }

    [GpuKernel]
    public static void InArrayAndUintSegmentKernel(
        [In] int[] ints,
        [In] ArraySegment<uint> uints,
        [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            ints[2] += 8;
            observed[0] = uints[1];
            uints[2] += 5u;
            observed[1] = ints[3];
        }
    }

    // --- Two T[] arguments that are one array, a slice of it, and a struct that puts the launch in table mode ---
    // The parameter list is the subject of this test: overlap table-mode marshaling across two top-level arrays, a Span slice, and a struct.
    [GpuKernel]
    public static void TwoArraysSliceAndStructKernel(
        int[] first,
        int[] second,
        Span<int> slice,
        DiffDeepBag bag,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0] += 1;
            first[2] += 10;
            observed[0] = second[1] + bag.Tag;
            observed[1] = slice[1] + bag.Data[0];
        }
    }

    // --- Elements whose host and device layouts differ: the group is converted as a whole ---
    [GpuKernel]
    public static void ConvertedSlicesKernel(
        Span<DiffVec2Padded> a,
        Span<DiffVec2Padded> b,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[1].A += 10f;
            observed[0] = b[0].A;
            b[1].V = new Vector2(b[1].V.X + 1f, 2f);
            observed[1] = a[2].V.X;
        }
    }

    [GpuKernel]
    public static void InConvertedSlicesKernel(
        [In] Span<DiffVec2Padded> a,
        [In] Span<DiffVec2Padded> b,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[1].A = 7f;
            observed[0] = b[0].A;
        }
    }

    [GpuKernel]
    public static void TwoConvertedRefsKernel(
        ref DiffVec2Padded first,
        ref DiffVec2Padded second,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first.A += 1f;
            second.A += 10f;
            observed[0] = first.A;
        }
    }

    [GpuKernel]
    public static void DeepBagSlicesKernel(Span<DiffDeepBag> a, Span<DiffDeepBag> b, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[1].Tag += 5;
            observed[0] = b[0].Tag;
            b[0].Data[0] += 100;
            observed[1] = a[1].Data[0];
        }
    }

    [GpuKernel]
    public static void RefAndSpanOfDeepBagsKernel(ref DiffDeepBag bag, Span<DiffDeepBag> bags, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            bag.Tag += 5;
            observed[0] = bags[1].Tag;
            bags[1].Data[0] += 100;
            observed[1] = bag.Data[0];
        }
    }

    // --- Two structs of two ints 4 bytes apart: the device aligns them to 4, so one region holds both ---
    [GpuKernel]
    public static void ShiftedPointsKernel(
        ref DiffOverlapPoint first,
        ref DiffOverlapPoint second,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first.Y += 10;
            observed[0] = second.X;
            second.Y += 100;
            observed[1] = first.Y;
        }
    }

    // --- Out beside other arguments that refer to its variable: the order of the writes, three, an element ---
    [GpuKernel]
    public static void OutThenRefWriteKernel(out int first, ref int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = second;
        }

        first = 7;
        second = 9;
    }

    [GpuKernel]
    public static void RefThenOutWriteKernel(out int first, ref int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = second;
        }

        second = 9;
        first = 7;
    }

    [GpuKernel]
    public static void OutAndTwoRefsOneVariableKernel(
        out int first,
        ref int second,
        ref int third,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = second;
        }

        first = 7;
        if (ThreadIndex.X == 0)
        {
            observed[1] = third;
        }
    }

    [GpuKernel]
    public static void OutElementAndItsArrayKernel(out int element, int[] array, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = array[1];
        }

        element = 7;
        if (ThreadIndex.X == 0)
        {
            observed[1] = array[1];
        }
    }

    // An out struct that holds an array: the kernel assigns default, as the C# method would
    [GpuKernel]
    public static void OutStructWithArrayKernel(out DiffDeepBag bag, [Out] int[] observed)
    {
        bag = default;
        if (ThreadIndex.X == 0)
        {
            observed[0] = 1;
        }
    }

    // --- An in parameter and a ref or out parameter that receive one variable: the in shows the writes (C# passes
    // in by reference) ---
    [GpuKernel]
    public static void InAndRefOneVariableKernel(in int first, ref int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            second += 10;
            observed[0] = first;
        }
    }

    [GpuKernel]
    public static void InAndOutOneVariableKernel(in int first, out int second, [Out] int[] observed)
    {
        second = 7;
        if (ThreadIndex.X == 0)
        {
            observed[0] = first;
        }
    }

    [GpuKernel]
    public static void InAndRefConvertedKernel(
        in DiffVec2Padded first,
        ref DiffVec2Padded second,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            second.A += 10f;
            observed[0] = first.A;
        }
    }

    [GpuKernel]
    public static void InFieldAndRefStructKernel(in int field, ref DiffOverlapPoint whole, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            whole.Y += 10;
            observed[0] = field;
        }
    }

    [GpuKernel]
    public static void InStructAndRefFieldKernel(in DiffOverlapPoint whole, ref int field, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            field += 10;
            observed[0] = whole.Y;
        }
    }

    // An in element of an array that the same launch passes: the write to the array shows through the in
    [GpuKernel]
    public static void InElementAndItsArrayKernel(in int element, int[] array, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            array[0] = 42;
            observed[0] = element;
        }
    }

    [GpuKernel]
    public static void InElementAndItsSliceKernel(in int element, Span<int> slice, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            slice[0] = 42;
            observed[0] = element;
        }
    }

    [GpuKernel]
    public static void InAndTwoRefsOneVariableKernel(
        in int first,
        ref int second,
        ref int third,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            second += 10;
            third += 100;
            observed[0] = first;
        }
    }

    // The in is read before the out is assigned: the caller's value, as C# reads it
    [GpuKernel]
    public static void InReadBeforeOutKernel(in int first, out int second, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = first;
        }

        second = 7;
    }
    // An out struct that holds arrays and a ref to the same variable: the ref reads the caller's value until the
    // out is assigned, as C# does, so the launcher must not clear the variable or drop its arrays first
    [GpuKernel]
    public static void OutStructAndRefOfItKernel(out DiffDeepBag bag, ref DiffDeepBag other, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = other.Tag;
            observed[1] = other.Data[1];
        }

        bag = default;
        if (ThreadIndex.X == 0)
        {
            observed[2] = other.Tag;
        }
    }

    // --- Overlapping views or fields at offsets that no device address aligns for all element types ---
    [GpuKernel]
    public static void TwoLongViewsKernel(Span<long> a, Span<long> b, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[0] += 10L;
            observed[0] = b[0];
        }
    }

    [GpuKernel]
    public static void TwoRefLongsKernel(ref long a, ref long b, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a += 10L;
            observed[0] = b;
        }
    }

    [GpuKernel]
    public static void TwoVector2ViewsKernel(Span<Vector2> a, Span<Vector2> b, [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[0] = new Vector2(a[0].X + 1f, a[0].Y + 2f);
            a[1] = new Vector2(a[1].X + 10f, a[1].Y + 20f);
            observed[0] = b[0].X;
            observed[1] = b[0].Y;
        }
    }

    // An in element of an [In] array: CPU paths share the group copy so the in parameter reads the kernel's write
    [GpuKernel]
    public static void InElementOfInArrayKernel(in int first, [In] int[] values, [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            values[0] += 10;
            values[2] += 10;
            observed[0] = first;
        }
    }

    // --- Overlapping arguments that the kernel only reads: each one is copied apart, whatever the offsets and layouts ---
    [GpuKernel]
    public static void TwoReadOnlyPaddedViewsKernel(
        ReadOnlySpan<DiffVec2Padded> a,
        ReadOnlySpan<DiffVec2Padded> b,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = a[0].A;
            observed[1] = a[0].V.X;
            observed[2] = a[1].V.Y;
            observed[3] = b[0].A;
            observed[4] = b[0].V.Y;
            observed[5] = b[1].A;
        }
    }

    [GpuKernel]
    public static void ReadOnlyPaddedViewAndFloatsKernel(
        ReadOnlySpan<DiffVec2Padded> padded,
        ReadOnlySpan<float> floats,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = padded[1].A;
            observed[1] = floats[3];
            observed[2] = padded[0].V.Y;
            observed[3] = floats[2];
        }
    }

    [GpuKernel]
    public static void TwoReadOnlyLongViewsKernel(ReadOnlySpan<long> a, ReadOnlySpan<long> b, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = a[0];
            observed[1] = a[1];
            observed[2] = b[0];
            observed[3] = b[1];
        }
    }

    [GpuKernel]
    public static void InStructAndReadOnlyFloatsKernel(
        in DiffVec2Padded element,
        ReadOnlySpan<float> floats,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = element.A;
            observed[1] = element.V.Y;
            observed[2] = floats[0];
            observed[3] = floats[2];
        }
    }

    // [In] views are copied in only, and the kernel can still write them: they are not read-only
    [GpuKernel]
    public static void TwoInLongViewsKernel([In] Span<long> a, [In] Span<long> b, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            a[0] += 10L;
            observed[0] = b[0];
        }
    }

    // The writable view reaches both read-only views, so the three are one group
    [GpuKernel]
    public static void WritablePaddedViewBesideReadOnlyViewsKernel(
        ReadOnlySpan<DiffVec2Padded> a,
        ReadOnlySpan<DiffVec2Padded> b,
        Span<DiffVec2Padded> writer,
        [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            writer[0].A += 10f;
            observed[0] = a[0].A;
            observed[1] = b[0].A;
        }
    }

    // --- A read-only argument that the kernel pins or takes the address of is no read-only argument: a write through
    // the pointer is seen through every argument that overlaps it, so it is compared as a writable one ---
    [GpuKernel]
    public static unsafe void FixedWriteReadOnlyViewKernel(
        ReadOnlySpan<int> a,
        ReadOnlySpan<int> b,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = a)
            {
                p[1] = 99;
            }

            observed[0] = b[0];
            observed[1] = a[1];
        }
    }

    // The pointer is taken in a device function that the kernel passes the view to
    [GpuKernel]
    public static void FixedWriteInDeviceFunctionKernel(
        ReadOnlySpan<int> a,
        ReadOnlySpan<int> b,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            PokeSecond(a);
            observed[0] = b[0];
            observed[1] = a[1];
        }
    }

    [GpuDeviceFunction]
    private static unsafe void PokeSecond(ReadOnlySpan<int> view)
    {
        fixed (int* p = view)
        {
            p[1] = 99;
        }
    }

    // The address of an element is taken and the view is only read otherwise
    [GpuKernel]
    public static unsafe void AddressOfElementWriteKernel(
        ReadOnlySpan<int> a,
        ReadOnlySpan<int> b,
        [Out] int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = &a[1])
            {
                *p = 55;
            }

            observed[0] = b[0];
        }
    }

    // The attribute is on the defining part of a partial method, which has no body; the implementing part pins the
    // view and writes through the pointer
    [GpuKernel]
    public static unsafe partial void FixedWritePartialKernel(
        ReadOnlySpan<int> a,
        ReadOnlySpan<int> b,
        [Out] int[] observed);

    public static unsafe partial void FixedWritePartialKernel(
        ReadOnlySpan<int> a,
        ReadOnlySpan<int> b,
        int[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            fixed (int* p = a)
            {
                p[1] = 99;
            }

            observed[0] = b[0];
            observed[1] = a[1];
        }
    }
}

/// <summary>
/// Explicit-layout struct whose two <see cref="long"/> fields overlap 4 bytes apart.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 12)]
public struct DiffSkewedLongs
{
    [FieldOffset(0)]
    public long A;

    [FieldOffset(4)]
    public long B;
}
