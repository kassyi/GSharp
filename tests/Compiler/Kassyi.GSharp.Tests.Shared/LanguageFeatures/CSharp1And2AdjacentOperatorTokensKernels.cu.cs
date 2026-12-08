#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // The managed path writes the kernel body again as C# text; a form is spelled so that the text means what the source meant.

    // NegatedNegation: a unary minus applied to a unary minus, which printed without a space is a decrement.
    // The kernel body and the device function spell the same statements; keep them identical, the tests compare them.
    public static partial class NegatedNegationKernels
    {
        [GpuDeviceFunction]
        public static int NegatedNegation(int t, int[] a)
        {
            int q = t;
            int r = q-- - -q + - -q;
            r += q * 1000;
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int q = t;
            int r = q-- - -q + - -q;
            r += q * 1000;
            o[t] = r;
        }

        // A function that touches no memory and holds no barrier has no managed copy: on the managed path this kernel calls
        // the compiled method, so only the native and CUDA paths run G# code here
        [GpuKernel]
        public static void NegatedNegationCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegation(t, a);
        }

        // A const field under two minus signs. Dropped parentheses give a decrement of a constant, which does not compile,
        // so these functions guard the build of the managed copy, not a value
        public const int NegatedSeed = 3;

        [GpuDeviceFunction]
        public static int NegatedNegationConst(int t, int[] a)
        {
            int r = - -NegatedSeed;
            r += t * - -NegatedSeed;
            r += - -NegatedNegationKernels.NegatedSeed - -t;
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationConstKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = - -NegatedSeed;
            r += t * - -NegatedSeed;
            r += - -NegatedNegationKernels.NegatedSeed - -t;
            o[t] = r;
        }

        [GpuKernel]
        public static void NegatedNegationConstCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationConst(t, a);
        }

        // A function that holds a sign pair and calls a function with a barrier, so that it is itself written again
        [GpuDeviceFunction]
        public static int NegatedNegationCallsFunction(int t, int[] a)
        {
            int q = t;
            int r = - -q;
            r += NegatedNegationAfterBarrier(t, a);
            return r;
        }

        // The host reference of the function above: the same statements, and the twin without the barrier (a plain method
        // that no kernel calls; keep the two identical, the tests compare them)
        public static int NegatedNegationCallsFunctionHost(int t, int[] a)
        {
            int q = t;
            int r = - -q;
            r += NegatedNegation(t, a);
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationCallsFunctionKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationCallsFunction(t, a);
        }

        // A function with a barrier and no sign pair, which a caller with a sign pair calls: the kernel below shows that the
        // caller itself is written again (a dropped parenthesis moves every element by exactly -1)
        [GpuDeviceFunction]
        public static int BarrierEcho(int t, int[] a)
        {
            int v = a[t];
            Gpu.SyncThreads();
            return v;
        }

        // The host reference of the function above, without the barrier
        public static int BarrierEchoHost(int t, int[] a)
        {
            int v = a[t];
            return v;
        }

        [GpuDeviceFunction]
        public static int NegatedNegationCallsEcho(int t, int[] a)
        {
            int q = t;
            int r = - -q;
            r += BarrierEcho(t, a);
            return r;
        }

        // The host reference of the function above (a plain method; keep the two identical)
        public static int NegatedNegationCallsEchoHost(int t, int[] a)
        {
            int q = t;
            int r = - -q;
            r += BarrierEchoHost(t, a);
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationCallsEchoKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationCallsEcho(t, a);
        }

        // The same statements on long, whose operators wrap through the _i64 helpers of the prelude
        public static long NegatedNegationLongBoundary(int t, long[] a)
        {
            long q = a[t];
            long r = - -q;
            r = r * 3 + (q - -q);
            r = r * 5 + (+ +q);
            r = r * 7 + (q + +q);
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationLongBoundaryBodyKernel(long[] o, long[] a)
        {
            int t = ThreadIndex.X;
            long q = a[t];
            long r = - -q;
            r = r * 3 + (q - -q);
            r = r * 5 + (+ +q);
            r = r * 7 + (q + +q);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static long NegatedNegationLongBoundaryCalled(int t, long[] a)
        {
            long q = a[t];
            long r = - -q;
            r = r * 3 + (q - -q);
            r = r * 5 + (+ +q);
            r = r * 7 + (q + +q);
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationLongBoundaryCallKernel(long[] o, long[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationLongBoundaryCalled(t, a);
        }

        // The operand is read from the input, so that the extremes of int reach the operators. The weights keep every term
        // in the result (an xor of the terms cancels to 0, which any spelling of them gives). The same statements stand
        // in three places (a called function, a kernel body, a function after a barrier); keep them identical
        [GpuDeviceFunction]
        public static int NegatedNegationBoundary(int t, int[] a)
        {
            int q = a[t];
            int r = - -q;
            r = r * 3 + (q - -q);
            r = r * 5 + (+ +q);
            r = r * 7 + (q + +q);
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationBoundaryKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationBoundary(t, a);
        }

        [GpuKernel]
        public static void NegatedNegationBoundaryBodyKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int q = a[t];
            int r = - -q;
            r = r * 3 + (q - -q);
            r = r * 5 + (+ +q);
            r = r * 7 + (q + +q);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NegatedNegationBoundaryAfterBarrier(int t, int[] a)
        {
            int q = a[t];
            Gpu.SyncThreads();
            int r = - -q;
            r = r * 3 + (q - -q);
            r = r * 5 + (+ +q);
            r = r * 7 + (q + +q);
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationBoundaryAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationBoundaryAfterBarrier(t, a);
        }

        [GpuDeviceFunction]
        public static int NegatedNegationAfterBarrier(int t, int[] a)
        {
            int q = t;
            Gpu.SyncThreads();
            int r = q-- - -q + - -q;
            r += q * 1000;
            return r;
        }

        [GpuKernel]
        public static void NegatedNegationAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NegatedNegationAfterBarrier(t, a);
        }
    }

    // AdjacentOperatorTokens: an operator next to a prefix operator that starts with the same character, in each spelling
    // of the pair that C# reads as two operators. The statements stand in the kernel body and in the two functions; keep
    // them identical, the tests compare them
    public static partial class AdjacentOperatorTokensKernels
    {
        [GpuDeviceFunction]
        public static int AdjacentOperatorTokens(int t, int[] a)
        {
            int p = t + 1;
            int r = p - -p;
            r += p + +p;
            r += p - - -p;
            r += p + + +p;
            r += - - -p;
            r += + + +p;
            r += -(-p) - -(-p);
            r += -(+p) - +(-p);
            r += p - -(-p);
            r += p + +(+p);
            r += p - --p;
            r += p + ++p;
            r += p - - --p;
            r += p + + ++p;
            r += p-- - -p;
            r += p++ + +p;
            r += - --p;
            r += + ++p;
            r += - -p-- - - -p;
            r += p * 1000;
            return r;
        }

        [GpuKernel]
        public static void AdjacentOperatorTokensKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int p = t + 1;
            int r = p - -p;
            r += p + +p;
            r += p - - -p;
            r += p + + +p;
            r += - - -p;
            r += + + +p;
            r += -(-p) - -(-p);
            r += -(+p) - +(-p);
            r += p - -(-p);
            r += p + +(+p);
            r += p - --p;
            r += p + ++p;
            r += p - - --p;
            r += p + + ++p;
            r += p-- - -p;
            r += p++ + +p;
            r += - --p;
            r += + ++p;
            r += - -p-- - - -p;
            r += p * 1000;
            o[t] = r;
        }

        [GpuKernel]
        public static void AdjacentOperatorTokensCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AdjacentOperatorTokens(t, a);
        }

        [GpuDeviceFunction]
        public static int AdjacentOperatorTokensAfterBarrier(int t, int[] a)
        {
            int p = t + 1;
            Gpu.SyncThreads();
            int r = p - -p;
            r += p + +p;
            r += p - - -p;
            r += p + + +p;
            r += - - -p;
            r += + + +p;
            r += -(-p) - -(-p);
            r += -(+p) - +(-p);
            r += p - -(-p);
            r += p + +(+p);
            r += p - --p;
            r += p + ++p;
            r += p - - --p;
            r += p + + ++p;
            r += p-- - -p;
            r += p++ + +p;
            r += - --p;
            r += + ++p;
            r += - -p-- - - -p;
            r += p * 1000;
            return r;
        }

        [GpuKernel]
        public static void AdjacentOperatorTokensAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AdjacentOperatorTokensAfterBarrier(t, a);
        }
    }
}
