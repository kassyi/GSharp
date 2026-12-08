#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // NullableCoalesceChain
    public static partial class NullableCoalesceChainKernels
    {

        [GpuDeviceFunction]
        public static int NullableCoalesceChain(int t, int[] a)
        {
            int? a1 = null, b1 = null, c1 = t;

            int r = a1 ?? b1 ?? c1 ?? 0;
            int? d1 = (t & 1) == 0 ? a1 : c1;
            r += d1 ?? (t > 4 ? 1 : 2);
            r += (a1 ?? 5) * 10;
            return r;
        }

        [GpuKernel]
        public static void NullableCoalesceChainKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int? a1 = null, b1 = null, c1 = t;

            int r = a1 ?? b1 ?? c1 ?? 0;
            int? d1 = (t & 1) == 0 ? a1 : c1;
            r += d1 ?? (t > 4 ? 1 : 2);
            r += (a1 ?? 5) * 10;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NullableCoalesceChainAfterBarrier(int t, int[] a)
        {
            int? a1 = null, b1 = null, c1 = t;
            Gpu.SyncThreads();
            int r = a1 ?? b1 ?? c1 ?? 0;
            int? d1 = (t & 1) == 0 ? a1 : c1;
            r += d1 ?? (t > 4 ? 1 : 2);
            r += (a1 ?? 5) * 10;
            return r;
        }

        [GpuKernel]
        public static void NullableCoalesceChainAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NullableCoalesceChainAfterBarrier(t, a);
        }
    }

    // NullableConversions
    public static partial class NullableConversionsKernels
    {

        [GpuDeviceFunction]
        public static double NullableConversions(int t, int[] a)
        {
            int? p = t % 2 == 0 ? t : (int?)null;

            long? l = p;
            double? d = p;
            int? back = (int?)l;
            double r = l.HasValue ? l.Value : -1;
            r += d.HasValue ? d.Value * 2 : -2;
            r += back.GetValueOrDefault(-3);
            return r;
        }

        [GpuKernel]
        public static void NullableConversionsKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int? p = t % 2 == 0 ? t : (int?)null;

            long? l = p;
            double? d = p;
            int? back = (int?)l;
            double r = l.HasValue ? l.Value : -1;
            r += d.HasValue ? d.Value * 2 : -2;
            r += back.GetValueOrDefault(-3);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double NullableConversionsAfterBarrier(int t, int[] a)
        {
            int? p = t % 2 == 0 ? t : (int?)null;
            Gpu.SyncThreads();
            long? l = p;
            double? d = p;
            int? back = (int?)l;
            double r = l.HasValue ? l.Value : -1;
            r += d.HasValue ? d.Value * 2 : -2;
            r += back.GetValueOrDefault(-3);
            return r;
        }

        [GpuKernel]
        public static void NullableConversionsAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NullableConversionsAfterBarrier(t, a);
        }
    }

    // NullableExplicitType
    public static partial class NullableExplicitTypeKernels
    {

        [GpuDeviceFunction]
        public static int NullableExplicitType(int t, int[] a)
        {
            Nullable<int> n = new Nullable<int>(t);
            Nullable<int> e = new Nullable<int>();

            int r = n.Value + (e.HasValue ? 1000 : 0) + (n.HasValue ? 100 : 0);
            return r;
        }

        [GpuKernel]
        public static void NullableExplicitTypeKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Nullable<int> n = new Nullable<int>(t);
            Nullable<int> e = new Nullable<int>();

            int r = n.Value + (e.HasValue ? 1000 : 0) + (n.HasValue ? 100 : 0);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NullableExplicitTypeAfterBarrier(int t, int[] a)
        {
            Nullable<int> n = new Nullable<int>(t);
            Nullable<int> e = new Nullable<int>();
            Gpu.SyncThreads();
            int r = n.Value + (e.HasValue ? 1000 : 0) + (n.HasValue ? 100 : 0);
            return r;
        }

        [GpuKernel]
        public static void NullableExplicitTypeAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NullableExplicitTypeAfterBarrier(t, a);
        }
    }

    public partial struct Nv { public int X; public Nv(int x) { X = x; } }

    // NullableStructValue
    public static partial class NullableStructValueKernels
    {

        [GpuDeviceFunction]
        public static int NullableStructValue(int t, int[] a)
        {
            Nv? v = t % 2 == 0 ? new Nv(t) : (Nv?)null;

            int r = v.HasValue ? v.Value.X : -1;
            r += (v ?? new Nv(100)).X;
            return r;
        }

        [GpuKernel]
        public static void NullableStructValueKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Nv? v = t % 2 == 0 ? new Nv(t) : (Nv?)null;

            int r = v.HasValue ? v.Value.X : -1;
            r += (v ?? new Nv(100)).X;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NullableStructValueAfterBarrier(int t, int[] a)
        {
            Nv? v = t % 2 == 0 ? new Nv(t) : (Nv?)null;
            Gpu.SyncThreads();
            int r = v.HasValue ? v.Value.X : -1;
            r += (v ?? new Nv(100)).X;
            return r;
        }

        [GpuKernel]
        public static void NullableStructValueAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NullableStructValueAfterBarrier(t, a);
        }
    }

    // NullableEqNull
    public static partial class NullableEqNullKernels
    {

        [GpuDeviceFunction]
        public static int NullableEqNull(int t, int[] a)
        {
            int? p = t % 2 == 0 ? t : (int?)null;
            int r = (p == null ? 1 : 0) + (null != p ? 2 : 0) + (p != null ? 4 : 0);
            return r;
        }

        [GpuKernel]
        public static void NullableEqNullKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int? p = t % 2 == 0 ? t : (int?)null;
            int r = (p == null ? 1 : 0) + (null != p ? 2 : 0) + (p != null ? 4 : 0);
            o[t] = r;
        }

        [GpuKernel]
        public static void NullableEqNullCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NullableEqNull(t, a);
        }
    }

    // IteratorForeach
    public static partial class IteratorForeachKernels
    {

        [GpuDeviceFunction]
        public static IEnumerable<int> Squares(int n) { for (int i = 0; i < n; i++) yield return i * i; }

        [GpuDeviceFunction]
        public static int IteratorForeach(int t, int[] a)
        {
            int r = 0;

            foreach (int x in Squares(t % 5 + 1)) r += x * 10 + 1;
            return r;
        }

        [GpuKernel]
        public static void IteratorForeachKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            foreach (int x in Squares(t % 5 + 1)) r += x * 10 + 1;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int IteratorForeachAfterBarrier(int t, int[] a)
        {
            int r = 0;
            Gpu.SyncThreads();
            foreach (int x in Squares(t % 5 + 1)) r += x * 10 + 1;
            return r;
        }

        [GpuKernel]
        public static void IteratorForeachAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = IteratorForeachAfterBarrier(t, a);
        }
    }

    // IteratorNested
    public static partial class IteratorNestedKernels
    {

        [GpuDeviceFunction]
        public static IEnumerable<int> Inner(int n) { for (int i = 0; i < n; i++) yield return i; }
        [GpuDeviceFunction]
        public static IEnumerable<int> Outer(int n, int k) { foreach (int x in Inner(n)) yield return x * k; yield return -1; }

        [GpuDeviceFunction]
        public static int IteratorNested(int t, int[] a)
        {
            int r = 0;

            foreach (int x in Outer(t % 4, 3)) r = r * 7 + x;
            return r;
        }

        [GpuKernel]
        public static void IteratorNestedKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            foreach (int x in Outer(t % 4, 3)) r = r * 7 + x;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int IteratorNestedAfterBarrier(int t, int[] a)
        {
            int r = 0;
            Gpu.SyncThreads();
            foreach (int x in Outer(t % 4, 3)) r = r * 7 + x;
            return r;
        }

        [GpuKernel]
        public static void IteratorNestedAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = IteratorNestedAfterBarrier(t, a);
        }
    }

    // IteratorYieldBreak
    public static partial class IteratorYieldBreakKernels
    {

        [GpuDeviceFunction]
        public static IEnumerable<int> UntilNeg(int n) { for (int i = 0; i < 10; i++) { if (i > n) yield break; yield return i - 2; } yield return 99; }

        [GpuDeviceFunction]
        public static int IteratorYieldBreak(int t, int[] a)
        {
            int r = 0;

            foreach (int x in UntilNeg(t % 6)) r = r * 3 + x;
            return r;
        }

        [GpuKernel]
        public static void IteratorYieldBreakKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            foreach (int x in UntilNeg(t % 6)) r = r * 3 + x;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int IteratorYieldBreakAfterBarrier(int t, int[] a)
        {
            int r = 0;
            Gpu.SyncThreads();
            foreach (int x in UntilNeg(t % 6)) r = r * 3 + x;
            return r;
        }

        [GpuKernel]
        public static void IteratorYieldBreakAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = IteratorYieldBreakAfterBarrier(t, a);
        }
    }

    public partial struct Res2 : IDisposable
    {
        public int[] Sink;
        public int Idx;
        public int Mul;
        public Res2(int[] sink, int idx, int mul) { Sink = sink; Idx = idx; Mul = mul; }
        [GpuDeviceFunction] public void Dispose() { Sink[Idx] = Sink[Idx] * 10 + Mul; }
    }

    // UsingNested
    public static partial class UsingNestedKernels
    {

        [GpuDeviceFunction]
        public static int UsingNested(int t, int[] a)
        {
            int r = 0;
            for (int i = 0; i < 3; i++)
            {
                using (Res2 x = new Res2(a, 8 + t, 1))
                using (Res2 y = new Res2(a, 8 + t, 2))
                {

                    if (i == 1) break;
                    r += x.Mul + y.Mul;
                }
            }
            r += a[8 + t];
            return r;
        }

        [GpuKernel]
        public static void UsingNestedKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;
            for (int i = 0; i < 3; i++)
            {
                using (Res2 x = new Res2(a, 8 + t, 1))
                using (Res2 y = new Res2(a, 8 + t, 2))
                {

                    if (i == 1) break;
                    r += x.Mul + y.Mul;
                }
            }
            r += a[8 + t];
            o[t] = r;
        }

        [GpuKernel]
        public static void UsingNestedCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UsingNested(t, a);
        }
    }
}
