#nullable enable
using System;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>An int and a float at the same offset: two views of one 4-byte cell.</summary>
[StructLayout(LayoutKind.Explicit)]
public struct DiffIntFloatUnion
{
    [FieldOffset(0)]
    public int Bits;

    [FieldOffset(0)]
    public float Value;
}

/// <summary>Two ints that an 8-byte view covers.</summary>
public struct DiffIntPair
{
    public int First;
    public int Second;
}

/// <summary>A struct that holds an int view over memory the caller also names as an element.</summary>
public struct DiffMemoryHolder
{
    public Memory<int> Window;
    public int Tag;
}

/// <summary>A struct that holds an array segment.</summary>
public struct DiffSegmentHolder
{
    public ArraySegment<int> Window;
    public int Tag;
}

/// <summary>
/// Differential kernels for an <c>in</c> parameter that views the memory another argument writes as another type: the
/// kernel reads the <c>in</c> value before and after the other argument's write, and C# gives the value after the write
/// because <c>in</c> is a reference.
/// </summary>
[SkipSnapshotConsistency("Differential execution tests for an in parameter that views the memory of another argument")]
public static partial class InAliasViewDifferentialKernels
{
    // The float is written four times in a loop that reads the in value on every round
    [GpuKernel]
    public static void ViewOfRefFloatKernel(in int bits, ref float value, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = bits;
            value = 2.0f;
            observed[1] = bits;
            long sum = 0L;
            for (int i = 0; i < 4; i++)
            {
                value += 1.0f;
                sum += bits;
            }

            observed[2] = sum;
        }
    }

    [GpuKernel]
    public static void ViewOfSpanFloatKernel(in int bits, Span<float> data, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = bits;
            data[0] = 2.0f;
            observed[1] = bits;
            long sum = 0L;
            for (int i = 0; i < 4; i++)
            {
                data[0] += 1.0f;
                sum += bits;
            }

            observed[2] = sum;
        }
    }

    [GpuKernel]
    public static void WideViewOfRefIntKernel(in long wide, ref int first, [Out] ulong[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = (ulong)wide;
            first = 9;
            observed[1] = (ulong)wide;
        }
    }

    // The in value is an element of the array that the struct argument holds. The kernel has no other memory it writes:
    // it records what it reads in the held array itself, so the held array is the only region beside the in value
    [GpuKernel]
    public static void HeldArrayElementViewKernel(in int head, DiffDeepBag bag)
    {
        if (ThreadIndex.X == 0)
        {
            bag.Data[1] = head;
            bag.Data[0] += 10;
            bag.Data[2] = head;
        }
    }

    [GpuKernel]
    public static void HeldMemoryElementViewKernel(in int head, DiffMemoryHolder holder)
    {
        if (ThreadIndex.X == 0)
        {
            holder.Window.Span[1] = head;
            holder.Window.Span[0] += 10;
            holder.Window.Span[2] = head;
        }
    }

    [GpuKernel]
    public static void HeldSegmentElementViewKernel(in int head, DiffSegmentHolder holder)
    {
        if (ThreadIndex.X == 0)
        {
            var segment = holder.Window;
            segment[1] = head;
            segment[0] += 10;
            segment[2] = head;
        }
    }

    // Every thread of two blocks reads the in value; thread 0 of block 0 writes the float and reads it again
    [GpuKernel]
    public static void MultiBlockViewOfRefFloatKernel(in int bits, ref float value, [Out] long[] observed,
        [Out] int[] allReads)
    {
        int tid = (BlockIndex.X * BlockDimension.X) + ThreadIndex.X;
        allReads[tid] = bits;
        // The write below changes the variable that bits views; the barrier orders it after the reads of block 0 only
        Gpu.SyncThreads();
        if (BlockIndex.X == 0 && ThreadIndex.X == 0)
        {
            observed[0] = bits;
            value = 2.0f;
            observed[1] = bits;
        }
    }

    // The in value is an 8-byte view over the int array that another argument holds
    [GpuKernel]
    public static void WideViewOfArrayKernel(in long wide, int[] data, [Out] ulong[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = (ulong)wide;
            data[1] = 9;
            observed[1] = (ulong)wide;
        }
    }

    // Two 8-byte views four bytes apart: no device address aligns both
    [GpuKernel]
    public static void MisalignedWideViewsKernel(in long wide, Span<long> data, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            observed[0] = wide;
            data[0] = 9;
            observed[1] = wide;
        }
    }

    // Only a read-only region sits beside the in value: nothing can write the memory it refers to
    [GpuKernel]
    public static void InBesideReadOnlySpanKernel(in float scale, ReadOnlySpan<float> data, [Out] float[] result)
    {
        int tid = (BlockIndex.X * BlockDimension.X) + ThreadIndex.X;
        if (tid < result.Length)
        {
            result[tid] = data[tid] * scale;
        }
    }

    [GpuKernel]
    public static void InBesideReadOnlyArrayKernel(in float scale, [GpuReadOnly] float[] data, [Out] float[] result)
    {
        int tid = (BlockIndex.X * BlockDimension.X) + ThreadIndex.X;
        if (tid < result.Length)
        {
            result[tid] = data[tid] * scale;
        }
    }

    // The in value is a field of a struct that the device lays out differently from the host
    [GpuKernel]
    public static void ConvertedFieldViewKernel(in float first, ref DiffVec2Padded element, [Out] float[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            element.A = 9f;
            observed[0] = first;
        }
    }

    // The only array is empty and the in value is read-only, so the launcher has nothing to copy back and wait for: it
    // must still wait for the kernel before it reads the error record, or the division by zero is missed
    [GpuKernel]
    public static void InStructDivideBesideEmptyArrayKernel(in DiffBoolPack divisor, int[] output)
    {
        if (ThreadIndex.X == 0)
        {
            int quotient = 100 / divisor.Mid;
            if (output.Length > 0)
            {
                output[0] = quotient;
            }
        }
    }

    [GpuKernel]
    public static void InScalarDivideBesideEmptyArrayKernel(in int divisor, int[] output)
    {
        if (ThreadIndex.X == 0)
        {
            int quotient = 100 / divisor;
            if (output.Length > 0)
            {
                output[0] = quotient;
            }
        }
    }

    // An in value converted from another type and a literal: a temporary, never an alias
    [GpuKernel]
    public static void InWideValueKernel(in long wide, ref int first, [Out] long[] observed)
    {
        if (ThreadIndex.X == 0)
        {
            first += 1;
            observed[0] = wide;
            observed[1] = first;
        }
    }
}
