#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    public delegate int OpJ(int x);

    // DelegateNullCompare
    public static partial class DelegateNullCompareKernels
    {

        [GpuDeviceFunction] private static int Sq(int x) { return x * x; }

        [GpuDeviceFunction]
        public static int DelegateNullCompare(int t, int[] a)
        {
            OpJ f = Sq;
            int r = (f != null ? 1 : 0) + (f == null ? 10 : 0) + f(t);
            return r;
        }

        [GpuKernel]
        public static void DelegateNullCompareKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            OpJ f = Sq;
            int r = (f != null ? 1 : 0) + (f == null ? 10 : 0) + f(t);
            o[t] = r;
        }

        [GpuKernel]
        public static void DelegateNullCompareCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = DelegateNullCompare(t, a);
        }
    }

    // DelegateFunc
    public static partial class DelegateFuncKernels
    {

        [GpuDeviceFunction] private static int Sq(int x) { return x * x; }

        [GpuDeviceFunction]
        public static int DelegateFunc(int t, int[] a)
        {
            Func<int, int> f = Sq;

            int r = f(t - 16);
            return r;
        }

        [GpuKernel]
        public static void DelegateFuncKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Func<int, int> f = Sq;

            int r = f(t - 16);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int DelegateFuncAfterBarrier(int t, int[] a)
        {
            Func<int, int> f = Sq;
            Gpu.SyncThreads();
            int r = f(t - 16);
            return r;
        }

        [GpuKernel]
        public static void DelegateFuncAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = DelegateFuncAfterBarrier(t, a);
        }
    }

    public delegate int OpK(int x);

    // DelegateGroupConversionCall
    public static partial class DelegateGroupConversionCallKernels
    {

        [GpuDeviceFunction] private static int Sq(int x) { return x * x; }
        [GpuDeviceFunction] private static int Neg(int x) { return -x; }

        [GpuDeviceFunction]
        public static int DelegateGroupConversionCall(int t, int[] a)
        {
            OpK f = Sq;
            OpK g = Neg;
            int r = f(t) + g(t) * 100;
            return r;
        }

        [GpuKernel]
        public static void DelegateGroupConversionCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            OpK f = Sq;
            OpK g = Neg;
            int r = f(t) + g(t) * 100;
            o[t] = r;
        }

        [GpuKernel]
        public static void DelegateGroupConversionCallCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = DelegateGroupConversionCall(t, a);
        }
    }

    // GenericDelegateFunc
    public static partial class GenericDelegateFuncKernels
    {

        [GpuDeviceFunction]
        public static long GenericDelegateFunc(int t, int[] a)
        {
            Func<int, long> f = delegate (int x) { return (long)x * 3; };
            Action<int> g = delegate (int x) { };

            g(t);
            long r = f(t);
            return r;
        }

        [GpuKernel]
        public static void GenericDelegateFuncKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Func<int, long> f = delegate (int x) { return (long)x * 3; };
            Action<int> g = delegate (int x) { };

            g(t);
            long r = f(t);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static long GenericDelegateFuncAfterBarrier(int t, int[] a)
        {
            Func<int, long> f = delegate (int x) { return (long)x * 3; };
            Action<int> g = delegate (int x) { };
            Gpu.SyncThreads();
            g(t);
            long r = f(t);
            return r;
        }

        [GpuKernel]
        public static void GenericDelegateFuncAfterBarrierKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = GenericDelegateFuncAfterBarrier(t, a);
        }
    }

    // AnonymousMethodBasic
    public static partial class AnonymousMethodBasicKernels
    {

        [GpuDeviceFunction]
        public static int AnonymousMethodBasic(int t, int[] a)
        {
            Func<int, int> f = delegate (int x) { return x * 2 + 1; };

            int r = f(t);
            return r;
        }

        [GpuKernel]
        public static void AnonymousMethodBasicKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Func<int, int> f = delegate (int x) { return x * 2 + 1; };

            int r = f(t);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int AnonymousMethodBasicAfterBarrier(int t, int[] a)
        {
            Func<int, int> f = delegate (int x) { return x * 2 + 1; };
            Gpu.SyncThreads();
            int r = f(t);
            return r;
        }

        [GpuKernel]
        public static void AnonymousMethodBasicAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AnonymousMethodBasicAfterBarrier(t, a);
        }
    }

    // AnonymousMethodCapture
    public static partial class AnonymousMethodCaptureKernels
    {

        [GpuDeviceFunction]
        public static int AnonymousMethodCapture(int t, int[] a)
        {
            int k = 1;
            Func<int> f = delegate { return k + t; };

            k = 5;
            int r = f();
            k = 100;
            r += f();
            return r;
        }

        [GpuKernel]
        public static void AnonymousMethodCaptureKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int k = 1;
            Func<int> f = delegate { return k + t; };

            k = 5;
            int r = f();
            k = 100;
            r += f();
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int AnonymousMethodCaptureAfterBarrier(int t, int[] a)
        {
            int k = 1;
            Func<int> f = delegate { return k + t; };
            Gpu.SyncThreads();
            k = 5;
            int r = f();
            k = 100;
            r += f();
            return r;
        }

        [GpuKernel]
        public static void AnonymousMethodCaptureAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AnonymousMethodCaptureAfterBarrier(t, a);
        }
    }

    public delegate void RefOp(ref int x);

    // AnonymousMethodOutRef
    public static partial class AnonymousMethodOutRefKernels
    {

        [GpuDeviceFunction]
        public static int AnonymousMethodOutRef(int t, int[] a)
        {
            RefOp f = delegate (ref int x) { x += 5; };
            int r = t;

            f(ref r);
            f(ref r);
            return r;
        }

        [GpuKernel]
        public static void AnonymousMethodOutRefKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            RefOp f = delegate (ref int x) { x += 5; };
            int r = t;

            f(ref r);
            f(ref r);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int AnonymousMethodOutRefAfterBarrier(int t, int[] a)
        {
            RefOp f = delegate (ref int x) { x += 5; };
            int r = t;
            Gpu.SyncThreads();
            f(ref r);
            f(ref r);
            return r;
        }

        [GpuKernel]
        public static void AnonymousMethodOutRefAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AnonymousMethodOutRefAfterBarrier(t, a);
        }
    }
}
