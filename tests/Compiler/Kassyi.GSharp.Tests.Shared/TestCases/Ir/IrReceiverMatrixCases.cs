using System;
using Kassyi.GSharp.Core;

namespace IrReceiverMatrixCases;

public ref struct MatrixHolder
{
    public Span<int> S;
}

public ref struct MatrixOuter
{
    public MatrixHolder H;
}

// Generated from one table (root x path x member x argument): a span variable, or a field of one, that is the receiver
// of Slice or the target of an indexer, whose argument holds a split and assigns the span or rebinds a ref. The
// native C++ build cannot write the rebinding of a ref local (MSVC C2228), so these are plan cases only.
public static class Cases
{
    [GpuKernel]
    public static void LocalVarSliceThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v.Slice((v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void LocalVarIndexThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[(v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void LocalVarIndexValueThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        v[(v = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void LocalFieldSliceThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        v.S.Slice((v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void LocalFieldIndexThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        v.S[(v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void LocalFieldIndexValueThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        v.S[(v.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void LocalNestedSliceThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        v.H.S.Slice((v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void LocalNestedIndexThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        v.H.S[(v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void LocalNestedIndexValueThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        v.H.S[(v.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalVarSliceThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r.Slice((r = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarSliceReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r.Slice((v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarSliceRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r.Slice((r = ref v2).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r[(r = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r[(v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r[(r = ref v2).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexValueThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r[(r = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalVarIndexValueReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r[(v = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalVarIndexValueRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> v = result.AsSpan(t, 1);
        Span<int> v2 = v;
        ref Span<int> r = ref v;
        r[(r = ref v2).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalFieldSliceThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S.Slice((r.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldSliceReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S.Slice((v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldSliceRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S.Slice((r = ref v2).S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S[(r.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S[(v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S[(r = ref v2).S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexValueThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S[(r.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalFieldIndexValueReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S[(v.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalFieldIndexValueRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixHolder v = default;
        v.S = result.AsSpan(t, 1);
        MatrixHolder v2 = v;
        ref MatrixHolder r = ref v;
        r.S[(r = ref v2).S.Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalNestedSliceThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S.Slice((r.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedSliceReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S.Slice((v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedSliceRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S.Slice((r = ref v2).H.S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S[(r.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S[(v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S[(r = ref v2).H.S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexValueThrough(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S[(r.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalNestedIndexValueReferent(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S[(v.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalNestedIndexValueRebind(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        MatrixOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        MatrixOuter v2 = v;
        ref MatrixOuter r = ref v;
        r.H.S[(r = ref v2).H.S.Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamVarSliceThrough(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p.Slice((p = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamVarSliceReferent(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p.Slice((q = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamVarSliceRebind(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p.Slice((p = ref other).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamVarIndexThrough(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p[(p = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamVarIndexReferent(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p[(q = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamVarIndexRebind(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p[(p = ref other).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamVarIndexValueThrough(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p[(p = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamVarIndexValueReferent(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p[(q = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamVarIndexValueRebind(ref Span<int> p, ref Span<int> q, ref Span<int> other, int[] log, int t)
    {
        p[(p = ref other).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamFieldSliceThrough(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S.Slice((p.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamFieldSliceReferent(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S.Slice((q.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamFieldSliceRebind(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S.Slice((p = ref other).S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamFieldIndexThrough(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S[(p.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamFieldIndexReferent(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S[(q.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamFieldIndexRebind(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S[(p = ref other).S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamFieldIndexValueThrough(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S[(p.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamFieldIndexValueReferent(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S[(q.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamFieldIndexValueRebind(ref MatrixHolder p, ref MatrixHolder q, ref MatrixHolder other, int[] log, int t)
    {
        p.S[(p = ref other).S.Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamNestedSliceThrough(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S.Slice((p.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamNestedSliceReferent(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S.Slice((q.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamNestedSliceRebind(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S.Slice((p = ref other).H.S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamNestedIndexThrough(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S[(p.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamNestedIndexReferent(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamNestedIndexRebind(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S[(p = ref other).H.S.Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void RefParamNestedIndexValueThrough(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S[(p.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamNestedIndexValueReferent(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void RefParamNestedIndexValueRebind(ref MatrixOuter p, ref MatrixOuter q, ref MatrixOuter other, int[] log, int t)
    {
        p.H.S[(p = ref other).H.S.Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void InParamVarSliceReferent(in Span<int> p, ref Span<int> q, int[] log, int t)
    {
        p.Slice((q = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void InParamVarIndexReferent(in Span<int> p, ref Span<int> q, int[] log, int t)
    {
        p[(q = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void InParamVarIndexValueReferent(in Span<int> p, ref Span<int> q, int[] log, int t)
    {
        p[(q = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void InParamFieldSliceReferent(in MatrixHolder p, ref MatrixHolder q, int[] log, int t)
    {
        p.S.Slice((q.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void InParamFieldIndexReferent(in MatrixHolder p, ref MatrixHolder q, int[] log, int t)
    {
        p.S[(q.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void InParamFieldIndexValueReferent(in MatrixHolder p, ref MatrixHolder q, int[] log, int t)
    {
        p.S[(q.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void InParamNestedSliceReferent(in MatrixOuter p, ref MatrixOuter q, int[] log, int t)
    {
        p.H.S.Slice((q.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void InParamNestedIndexReferent(in MatrixOuter p, ref MatrixOuter q, int[] log, int t)
    {
        p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void InParamNestedIndexValueReferent(in MatrixOuter p, ref MatrixOuter q, int[] log, int t)
    {
        p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void ValueParamVarSliceThrough(Span<int> p, int[] log, int t)
    {
        p.Slice((p = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void ValueParamVarIndexThrough(Span<int> p, int[] log, int t)
    {
        p[(p = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void ValueParamVarIndexValueThrough(Span<int> p, int[] log, int t)
    {
        p[(p = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void ValueParamFieldSliceThrough(MatrixHolder p, int[] log, int t)
    {
        p.S.Slice((p.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void ValueParamFieldIndexThrough(MatrixHolder p, int[] log, int t)
    {
        p.S[(p.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void ValueParamFieldIndexValueThrough(MatrixHolder p, int[] log, int t)
    {
        p.S[(p.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }

    [GpuDeviceFunction]
    public static void ValueParamNestedSliceThrough(MatrixOuter p, int[] log, int t)
    {
        p.H.S.Slice((p.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5;
    }

    [GpuDeviceFunction]
    public static void ValueParamNestedIndexThrough(MatrixOuter p, int[] log, int t)
    {
        p.H.S[(p.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0)] = 5;
    }

    [GpuDeviceFunction]
    public static void ValueParamNestedIndexValueThrough(MatrixOuter p, int[] log, int t)
    {
        p.H.S[(p.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    }
}
