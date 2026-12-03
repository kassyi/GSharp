#nullable enable
using System;
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Tuples of shapes that stress the shadow keys, the arities whose last <c>Rest</c> holds one element, the device layout
/// of small elements, and the forms that hold a tuple inside another type: a <c>Nullable</c>, a span, a local, shared
/// memory, the auto result and a StackLinq query.
/// </summary>
public static partial class TupleShapeDifferentialKernels
{
    // Two shapes whose element types are the same in the same order once nested tuples are flattened
    [GpuKernel]
    public static void NestedFirstPairKernel(((int, int), int, int) t, int[] o)
    {
        o[0] = t.Item1.Item1;
        o[1] = t.Item1.Item2;
        o[2] = t.Item2;
        o[3] = t.Item3;
    }

    [GpuKernel]
    public static void NestedFirstTripleKernel(((int, int, int), int) t, int[] o)
    {
        o[0] = t.Item1.Item1;
        o[1] = t.Item1.Item2;
        o[2] = t.Item1.Item3;
        o[3] = t.Item2;
    }

    [GpuKernel]
    public static void NestedMiddlePairKernel((int, (int, int), int) t, int[] o)
    {
        o[0] = t.Item1;
        o[1] = t.Item2.Item1;
        o[2] = t.Item2.Item2;
        o[3] = t.Item3;
    }

    [GpuKernel]
    public static void NestedLastTripleKernel((int, (int, int, int)) t, int[] o)
    {
        o[0] = t.Item1;
        o[1] = t.Item2.Item1;
        o[2] = t.Item2.Item2;
        o[3] = t.Item2.Item3;
    }

    // Item8 is the one element of Rest
    [GpuKernel]
    public static void EightKernel((int, int, int, int, int, int, int, int) t, int[] o)
    {
        o[0] = t.Item1;
        o[1] = t.Item7;
        o[2] = t.Item8;
    }

    // Item15 is the one element of Rest.Rest
    [GpuKernel]
    public static void FifteenKernel(
        (int, int, int, int, int, int, int, int, int, int, int, int, int, int, int) t, int[] o)
    {
        o[0] = t.Item8;
        o[1] = t.Item14;
        o[2] = t.Item15;
    }

    [GpuKernel]
    public static void SixteenKernel(
        (int, int, int, int, int, int, int, int, int, int, int, int, int, int, int, int) t, int[] o)
    {
        o[0] = t.Item8;
        o[1] = t.Item15;
        o[2] = t.Item16;
    }

    // A pair, and a pair that holds a pair: two constructions of one generic ValueTuple<T1, T2>
    [GpuKernel]
    public static void PairKernel((int, int) t, int[] o)
    {
        o[0] = t.Item1 - t.Item2;
    }

    [GpuKernel]
    public static void PairOfPairKernel((int, (int, int)) t, int[] o)
    {
        o[0] = t.Item1 + t.Item2.Item1 * 10 + t.Item2.Item2 * 100;
    }

    // bool and char have device sizes of their own (1 and 2 bytes)
    [GpuKernel]
    public static void SmallElementsKernel((bool Flag, char Letter, int Count) t, int[] o)
    {
        o[0] = t.Flag ? 1 : 0;
        o[1] = t.Letter;
        o[2] = t.Count;
    }

    [GpuKernel]
    public static void NullableTupleKernel((int A, int B)? p, int[] o)
    {
        o[0] = p.HasValue ? p.Value.A * 10 + p.Value.B : -1;
    }

    [GpuKernel]
    public static void SpanTupleKernel(Span<(int A, int B)> s)
    {
        int i = ThreadIndex.X;
        if (i < s.Length)
        {
            s[i].A = s[i].A + s[i].B;
        }
    }

    [GpuKernel]
    public static void TupleLocalKernel((int A, int B) p, int[] o)
    {
        var copy = p;
        copy.A = copy.A * 2;
        o[0] = copy.A;
        o[1] = p.A;
    }

    [GpuKernel]
    public static void SharedTupleKernel(int[] values, int[] o)
    {
        var shared = new SharedMemory<(int Value, int Square)>(32);
        int i = ThreadIndex.X;
        shared[i].Value = values[i];
        shared[i].Square = values[i] * values[i];
        Gpu.SyncThreads();
        o[i] = shared[31 - i].Value + shared[31 - i].Square;
    }

    [GpuKernel]
    public static (int, int) ReturnTupleKernel(int x)
    {
        (int, int) r = default;
        r.Item1 = x + ThreadIndex.X;
        r.Item2 = -x;
        return r;
    }

    [GpuKernel]
    public static void StackLinqTupleKernel((int A, int B)[] a, int[] o)
    {
        if (ThreadIndex.X == 0)
        {
            o[0] = a.AsStackEnumerable().Sum(t => t.A * t.B);
        }
    }
}
