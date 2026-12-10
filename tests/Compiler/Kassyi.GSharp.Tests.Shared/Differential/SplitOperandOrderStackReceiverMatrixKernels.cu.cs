using Kassyi.GSharp.Core;
#if GSHARP_BOTH_STACKS
using System;
#endif

namespace Kassyi.GSharp.Tests.Shared.Differential;

#if GSHARP_BOTH_STACKS
/// <summary>A ref struct with a ref struct field.</summary>
public ref struct StackOrderSpanOuter
{
    public StackOrderSpanHolder H;
}

#endif
/// <summary>
/// The receiver of a call and the target of an indexer that is a span variable, or a field of one, by the root of its
/// path (a local, a ref local), the path (none, a field, a field of a field), the member (<c>Slice</c>, the indexer
/// with a split in the index, the indexer with a split in the value) and the argument that assigns the span (through
/// the root, or through another name of the variable the root refers to). The argument holds a split. Generated from
/// one table; the expected values are the C# of one thread, run by a reference program.
/// </summary>
[SkipSnapshotConsistency("Built only with both CPU paths on stacks, where the state machine would reject it")]
public static partial class SplitOperandOrderStackReceiverMatrixKernels
{
#if GSHARP_BOTH_STACKS
    public const uint Full = 0xFFFFFFFFu;

    [GpuKernel]
    public static void LocalVarSliceThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        v.Slice((v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void LocalVarIndexThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        v[(v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void LocalVarIndexValueThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        v[(v = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void LocalFieldSliceThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        v.S.Slice((v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void LocalFieldIndexThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        v.S[(v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void LocalFieldIndexValueThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        v.S[(v.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void LocalNestedSliceThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        v.H.S.Slice((v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void LocalNestedIndexThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        v.H.S[(v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void LocalNestedIndexValueThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        v.H.S[(v.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalVarSliceThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> r = ref v;
        r.Slice((r = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarSliceReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> r = ref v;
        r.Slice((v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> r = ref v;
        r[(r = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> r = ref v;
        r[(v = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalVarIndexValueThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> r = ref v;
        r[(r = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalVarIndexValueReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        ref Span<int> r = ref v;
        r[(v = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalFieldSliceThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        ref StackOrderSpanHolder r = ref v;
        r.S.Slice((r.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldSliceReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        ref StackOrderSpanHolder r = ref v;
        r.S.Slice((v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        ref StackOrderSpanHolder r = ref v;
        r.S[(r.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        ref StackOrderSpanHolder r = ref v;
        r.S[(v.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalFieldIndexValueThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        ref StackOrderSpanHolder r = ref v;
        r.S[(r.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalFieldIndexValueReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        ref StackOrderSpanHolder r = ref v;
        r.S[(v.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalNestedSliceThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        ref StackOrderSpanOuter r = ref v;
        r.H.S.Slice((r.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedSliceReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        ref StackOrderSpanOuter r = ref v;
        r.H.S.Slice((v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0), 1)[0] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        ref StackOrderSpanOuter r = ref v;
        r.H.S[(r.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        ref StackOrderSpanOuter r = ref v;
        r.H.S[(v.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void RefLocalNestedIndexValueThroughKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        ref StackOrderSpanOuter r = ref v;
        r.H.S[(r.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void RefLocalNestedIndexValueReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        ref StackOrderSpanOuter r = ref v;
        r.H.S[(v.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void InParamVarIndexReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        InParamVarIndexReferentBody(in v, ref v, log, t);
    }

    [GpuDeviceFunction]
    public static void InParamVarIndexReferentBody(in Span<int> p, ref Span<int> q, int[] log, int t)
    {
        p[(q = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void InParamVarIndexValueReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        Span<int> v = result.AsSpan(t, 1);
        InParamVarIndexValueReferentBody(in v, ref v, log, t);
    }

    [GpuDeviceFunction]
    public static void InParamVarIndexValueReferentBody(in Span<int> p, ref Span<int> q, int[] log, int t)
    {
        p[(q = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void InParamFieldIndexReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        InParamFieldIndexReferentBody(in v, ref v, log, t);
    }

    [GpuDeviceFunction]
    public static void InParamFieldIndexReferentBody(in StackOrderSpanHolder p, ref StackOrderSpanHolder q, int[] log, int t)
    {
        p.S[(q.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void InParamFieldIndexValueReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanHolder v = default;
        v.S = result.AsSpan(t, 1);
        InParamFieldIndexValueReferentBody(in v, ref v, log, t);
    }

    [GpuDeviceFunction]
    public static void InParamFieldIndexValueReferentBody(in StackOrderSpanHolder p, ref StackOrderSpanHolder q, int[] log, int t)
    {
        p.S[(q.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

    [GpuKernel]
    public static void InParamNestedIndexReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        InParamNestedIndexReferentBody(in v, ref v, log, t);
    }

    [GpuDeviceFunction]
    public static void InParamNestedIndexReferentBody(in StackOrderSpanOuter p, ref StackOrderSpanOuter q, int[] log, int t)
    {
        p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(Full, 1, 0)] = 5;
    }

    [GpuKernel]
    public static void InParamNestedIndexValueReferentKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }
        StackOrderSpanOuter v = default;
        v.H.S = result.AsSpan(t, 1);
        InParamNestedIndexValueReferentBody(in v, ref v, log, t);
    }

    [GpuDeviceFunction]
    public static void InParamNestedIndexValueReferentBody(in StackOrderSpanOuter p, ref StackOrderSpanOuter q, int[] log, int t)
    {
        p.H.S[(q.H.S = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(Full, 5, 0);
    }

#endif
}
