#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // The managed path writes the kernel body again as C# text; a form is spelled so that the text means what the source meant.

    // NegatedNegation: a unary minus applied to a unary minus, which printed without a space is a decrement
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
    // of the pair that C# reads as two operators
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
