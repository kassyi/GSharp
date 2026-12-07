#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // OutParams
    public static partial class OutParamsKernels
    {

        [GpuDeviceFunction] private static bool TryDiv(int x, int y, out int q) { if (y == 0) { q = 0; return false; } q = x / y; return true; }
        [GpuDeviceFunction] private static void Fill(int t, out int r) { if (t > 3) { r = 1; return; } r = 2; }

        [GpuDeviceFunction]
        public static int OutParams(int t, int[] a)
        {
            int q;

            bool ok = TryDiv(t * 7, t % 4, out q);
            int f;
            Fill(t, out f);
            int r = (ok ? 1000 : 0) + q + f * 100;
            return r;
        }

        [GpuKernel]
        public static void OutParamsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int q;

            bool ok = TryDiv(t * 7, t % 4, out q);
            int f;
            Fill(t, out f);
            int r = (ok ? 1000 : 0) + q + f * 100;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int OutParamsAfterBarrier(int t, int[] a)
        {
            int q;
            Gpu.SyncThreads();
            bool ok = TryDiv(t * 7, t % 4, out q);
            int f;
            Fill(t, out f);
            int r = (ok ? 1000 : 0) + q + f * 100;
            return r;
        }

        [GpuKernel]
        public static void OutParamsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = OutParamsAfterBarrier(t, a);
        }
    }

    public partial struct V6 { public int X; }

    // RefParams
    public static partial class RefParamsKernels
    {

        [GpuDeviceFunction] private static void Swap(ref int x, ref int y) { int k = x; x = y; y = k; }
        [GpuDeviceFunction] private static void Inc(ref int x) { x++; }

        [GpuDeviceFunction]
        public static int RefParams(int t, int[] a)
        {
            int p = t, q = -t;
            V6 v = new V6 { X = 4 };
            int i = 8 + 2 * t;
            a[i] = 10;
            a[i + 1] = 20;

            Swap(ref p, ref q);
            Swap(ref a[i], ref a[i + 1]);
            Inc(ref v.X);
            Inc(ref a[i]);
            int r = p * 1000 + q * 100 + a[i] * 10 + a[i + 1] + v.X * 10000;
            return r;
        }

        [GpuKernel]
        public static void RefParamsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int p = t, q = -t;
            V6 v = new V6 { X = 4 };
            int i = 8 + 2 * t;
            a[i] = 10;
            a[i + 1] = 20;

            Swap(ref p, ref q);
            Swap(ref a[i], ref a[i + 1]);
            Inc(ref v.X);
            Inc(ref a[i]);
            int r = p * 1000 + q * 100 + a[i] * 10 + a[i + 1] + v.X * 10000;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int RefParamsAfterBarrier(int t, int[] a)
        {
            int p = t, q = -t;
            V6 v = new V6 { X = 4 };
            int i = 8 + 2 * t;
            a[i] = 10;
            a[i + 1] = 20;
            Gpu.SyncThreads();
            Swap(ref p, ref q);
            Swap(ref a[i], ref a[i + 1]);
            Inc(ref v.X);
            Inc(ref a[i]);
            int r = p * 1000 + q * 100 + a[i] * 10 + a[i + 1] + v.X * 10000;
            return r;
        }

        [GpuKernel]
        public static void RefParamsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = RefParamsAfterBarrier(t, a);
        }
    }

    // RefAliasSameVariable
    public static partial class RefAliasSameVariableKernels
    {

        [GpuDeviceFunction] private static void Add2(ref int x, ref int y) { x += 1; y += 10; x *= 2; }

        [GpuDeviceFunction]
        public static int RefAliasSameVariable(int t, int[] a)
        {
            int r = t;

            Add2(ref r, ref r);
            return r;
        }

        [GpuKernel]
        public static void RefAliasSameVariableKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = t;

            Add2(ref r, ref r);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int RefAliasSameVariableAfterBarrier(int t, int[] a)
        {
            int r = t;
            Gpu.SyncThreads();
            Add2(ref r, ref r);
            return r;
        }

        [GpuKernel]
        public static void RefAliasSameVariableAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = RefAliasSameVariableAfterBarrier(t, a);
        }
    }

    // RecursionDevice
    public static partial class RecursionDeviceKernels
    {

        [GpuDeviceFunction]
        public static int Fact(int n) { return n <= 1 ? 1 : n * Fact(n - 1); }

        [GpuDeviceFunction]
        public static int RecursionDevice(int t, int[] a)
        {

            int r = Fact(t % 6);
            return r;
        }

        [GpuKernel]
        public static void RecursionDeviceKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = Fact(t % 6);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int RecursionDeviceAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = Fact(t % 6);
            return r;
        }

        [GpuKernel]
        public static void RecursionDeviceAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = RecursionDeviceAfterBarrier(t, a);
        }
    }

    // MutualRecursionDevice
    public static partial class MutualRecursionDeviceKernels
    {

        [GpuDeviceFunction]
        public static int IsEven(int n) { return n == 0 ? 1 : IsOdd(n - 1); }
        [GpuDeviceFunction]
        public static int IsOdd(int n) { return n == 0 ? 0 : IsEven(n - 1); }

        [GpuDeviceFunction]
        public static int MutualRecursionDevice(int t, int[] a)
        {

            int r = IsEven(t % 9) + IsOdd(t % 7) * 10;
            return r;
        }

        [GpuKernel]
        public static void MutualRecursionDeviceKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = IsEven(t % 9) + IsOdd(t % 7) * 10;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int MutualRecursionDeviceAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = IsEven(t % 9) + IsOdd(t % 7) * 10;
            return r;
        }

        [GpuKernel]
        public static void MutualRecursionDeviceAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = MutualRecursionDeviceAfterBarrier(t, a);
        }
    }
}
