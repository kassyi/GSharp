#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // ArrayLengthOnly
    public static partial class ArrayLengthOnlyKernels
    {

        [GpuDeviceFunction]
        public static int ArrayLengthOnly(int t, int[] a)
        {

            int r = a.Length * 100 + t;
            return r;
        }

        [GpuKernel]
        public static void ArrayLengthOnlyKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = a.Length * 100 + t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ArrayLengthOnlyAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = a.Length * 100 + t;
            return r;
        }

        [GpuKernel]
        public static void ArrayLengthOnlyAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ArrayLengthOnlyAfterBarrier(t, a);
        }
    }

    // ArrayNullCompare
    public static partial class ArrayNullCompareKernels
    {

        [GpuDeviceFunction]
        public static int ArrayNullCompare(int t, int[] a)
        {

            int r = a == null ? -1 : a.Length;
            r += a != null ? 1000 : 0;
            return r;
        }

        [GpuKernel]
        public static void ArrayNullCompareKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = a == null ? -1 : a.Length;
            r += a != null ? 1000 : 0;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ArrayNullCompareAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = a == null ? -1 : a.Length;
            r += a != null ? 1000 : 0;
            return r;
        }

        [GpuKernel]
        public static void ArrayNullCompareAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ArrayNullCompareAfterBarrier(t, a);
        }
    }

    // ArrayInitializers
    public static partial class ArrayInitializersKernels
    {

        [GpuDeviceFunction]
        public static int ArrayInitializers(int t, int[] a)
        {
            int[] x = { t, 2, 3 };
            int[] y = new int[] { t * 2, 5 };

            int r = x[0] + x[2] + y[0] + y[1] + x.Length * 10 + y.Length * 100;
            return r;
        }

        [GpuKernel]
        public static void ArrayInitializersKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int[] x = { t, 2, 3 };
            int[] y = new int[] { t * 2, 5 };

            int r = x[0] + x[2] + y[0] + y[1] + x.Length * 10 + y.Length * 100;
            o[t] = r;
        }

        [GpuKernel]
        public static void ArrayInitializersCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ArrayInitializers(t, a);
        }
    }

    // ArrayIndexTypes
    public static partial class ArrayIndexTypesKernels
    {

        [GpuDeviceFunction]
        public static int ArrayIndexTypes(int t, int[] a)
        {
            uint iu = (uint)(t & 7);
            long il = t & 7;
            byte ib = (byte)(t & 7);
            short isx = (short)(t & 3);

            int r = a[iu] + a[il] + a[ib] + a[isx];
            return r;
        }

        [GpuKernel]
        public static void ArrayIndexTypesKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            uint iu = (uint)(t & 7);
            long il = t & 7;
            byte ib = (byte)(t & 7);
            short isx = (short)(t & 3);

            int r = a[iu] + a[il] + a[ib] + a[isx];
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ArrayIndexTypesAfterBarrier(int t, int[] a)
        {
            uint iu = (uint)(t & 7);
            long il = t & 7;
            byte ib = (byte)(t & 7);
            short isx = (short)(t & 3);
            Gpu.SyncThreads();
            int r = a[iu] + a[il] + a[ib] + a[isx];
            return r;
        }

        [GpuKernel]
        public static void ArrayIndexTypesAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ArrayIndexTypesAfterBarrier(t, a);
        }
    }

    // ArrayParamMutate
    public static partial class ArrayParamMutateKernels
    {

        [GpuDeviceFunction] private static void FillTwice(int[] x, int i, int v) { x[i] = v; x[i + 1] = v * 2; }

        [GpuDeviceFunction]
        public static int ArrayParamMutate(int t, int[] a)
        {
            int i = 8 + 2 * t;

            FillTwice(a, i, t);
            int r = a[i] + a[i + 1];
            return r;
        }

        [GpuKernel]
        public static void ArrayParamMutateKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int i = 8 + 2 * t;

            FillTwice(a, i, t);
            int r = a[i] + a[i + 1];
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ArrayParamMutateAfterBarrier(int t, int[] a)
        {
            int i = 8 + 2 * t;
            Gpu.SyncThreads();
            FillTwice(a, i, t);
            int r = a[i] + a[i + 1];
            return r;
        }

        [GpuKernel]
        public static void ArrayParamMutateAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ArrayParamMutateAfterBarrier(t, a);
        }
    }

    // ArrayNewLocal
    public static partial class ArrayNewLocalKernels
    {

        [GpuDeviceFunction]
        public static int ArrayNewLocal(int t, int[] a)
        {
            int[] x = new int[4];
            for (int i = 0; i < x.Length; i++) x[i] = i * t;

            int r = x[3] + x.Length;
            return r;
        }

        [GpuKernel]
        public static void ArrayNewLocalKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int[] x = new int[4];
            for (int i = 0; i < x.Length; i++) x[i] = i * t;

            int r = x[3] + x.Length;
            o[t] = r;
        }

        [GpuKernel]
        public static void ArrayNewLocalCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ArrayNewLocal(t, a);
        }
    }

    // StringParamDevice
    public static partial class StringParamDeviceKernels
    {

        [GpuDeviceFunction]
        public static int Len(string? s) { return s == null ? -1 : s.Length + (s.Length > 1 ? s[1] : 0); }
        [GpuDeviceFunction]
        public static bool Same(string s, string u) { return s == u; }

        [GpuDeviceFunction]
        public static int StringParamDevice(int t, int[] a)
        {

            int r = Len("hello") + Len(null) * 1000 + (Same("ab", "ab") ? 1 : 0) + (Same("ab", "ac") ? 10 : 0) + t;
            return r;
        }

        [GpuKernel]
        public static void StringParamDeviceKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = Len("hello") + Len(null) * 1000 + (Same("ab", "ab") ? 1 : 0) + (Same("ab", "ac") ? 10 : 0) + t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StringParamDeviceAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = Len("hello") + Len(null) * 1000 + (Same("ab", "ab") ? 1 : 0) + (Same("ab", "ac") ? 10 : 0) + t;
            return r;
        }

        [GpuKernel]
        public static void StringParamDeviceAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StringParamDeviceAfterBarrier(t, a);
        }
    }

    // CoalesceStringArgument
    public static partial class CoalesceStringArgumentKernels
    {

        [GpuDeviceFunction]
        public static int Len(string? s) { return s == null ? -1 : s.Length; }
        [GpuDeviceFunction]
        public static int Pick2(string? s, string? u) { return Len(s ?? u) + Len(s != null ? s : "z"); }

        [GpuDeviceFunction]
        public static int CoalesceStringArgument(int t, int[] a)
        {

            int r = Pick2(null, "ab") + Pick2("xyz", null) * 10 + Pick2(null, null) * 100 + t;
            return r;
        }

        [GpuKernel]
        public static void CoalesceStringArgumentKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = Pick2(null, "ab") + Pick2("xyz", null) * 10 + Pick2(null, null) * 100 + t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int CoalesceStringArgumentAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = Pick2(null, "ab") + Pick2("xyz", null) * 10 + Pick2(null, null) * 100 + t;
            return r;
        }

        [GpuKernel]
        public static void CoalesceStringArgumentAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CoalesceStringArgumentAfterBarrier(t, a);
        }
    }
}
