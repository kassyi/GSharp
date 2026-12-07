#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // PrecAssignInExpr
    public static partial class PrecAssignInExprKernels
    {

        [GpuDeviceFunction]
        public static int PrecAssignInExpr(int t, int[] a)
        {
            int p = 0;

            int r = (p = t + 3) + p;
            r += p * 100;
            return r;
        }

        [GpuKernel]
        public static void PrecAssignInExprKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int p = 0;

            int r = (p = t + 3) + p;
            r += p * 100;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PrecAssignInExprAfterBarrier(int t, int[] a)
        {
            int p = 0;
            Gpu.SyncThreads();
            int r = (p = t + 3) + p;
            r += p * 100;
            return r;
        }

        [GpuKernel]
        public static void PrecAssignInExprAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PrecAssignInExprAfterBarrier(t, a);
        }
    }

    // PrecChainAssign
    public static partial class PrecChainAssignKernels
    {

        [GpuDeviceFunction]
        public static int PrecChainAssign(int t, int[] a)
        {
            int p, q;

            p = q = t;
            int r = p * 10 + q;
            return r;
        }

        [GpuKernel]
        public static void PrecChainAssignKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int p, q;

            p = q = t;
            int r = p * 10 + q;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PrecChainAssignAfterBarrier(int t, int[] a)
        {
            int p, q;
            Gpu.SyncThreads();
            p = q = t;
            int r = p * 10 + q;
            return r;
        }

        [GpuKernel]
        public static void PrecChainAssignAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PrecChainAssignAfterBarrier(t, a);
        }
    }

    // ConditionalOperator
    public static partial class ConditionalOperatorKernels
    {

        [GpuDeviceFunction]
        public static double ConditionalOperator(int t, int[] a)
        {

            double r = (t & 1) == 0 ? 1 : 2.5;
            r += t > 3 ? (byte)1 : 200;
            r += (t > 8 ? 5 : 10L);
            r += t < 8 ? 1 : t < 16 ? 2 : t < 24 ? 3 : 4;
            r += (t & 2) != 0 ? 'a' : 1;
            return r;
        }

        [GpuKernel]
        public static void ConditionalOperatorKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;

            double r = (t & 1) == 0 ? 1 : 2.5;
            r += t > 3 ? (byte)1 : 200;
            r += (t > 8 ? 5 : 10L);
            r += t < 8 ? 1 : t < 16 ? 2 : t < 24 ? 3 : 4;
            r += (t & 2) != 0 ? 'a' : 1;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double ConditionalOperatorAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            double r = (t & 1) == 0 ? 1 : 2.5;
            r += t > 3 ? (byte)1 : 200;
            r += (t > 8 ? 5 : 10L);
            r += t < 8 ? 1 : t < 16 ? 2 : t < 24 ? 3 : 4;
            r += (t & 2) != 0 ? 'a' : 1;
            return r;
        }

        [GpuKernel]
        public static void ConditionalOperatorAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ConditionalOperatorAfterBarrier(t, a);
        }
    }

    // PrecNestedTernary
    public static partial class PrecNestedTernaryKernels
    {

        [GpuDeviceFunction]
        public static int PrecNestedTernary(int t, int[] a)
        {

            int r = t > 3 ? t > 6 ? 1 : 2 : t > 1 ? 3 : 4;
            return r;
        }

        [GpuKernel]
        public static void PrecNestedTernaryKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = t > 3 ? t > 6 ? 1 : 2 : t > 1 ? 3 : 4;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PrecNestedTernaryAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = t > 3 ? t > 6 ? 1 : 2 : t > 1 ? 3 : 4;
            return r;
        }

        [GpuKernel]
        public static void PrecNestedTernaryAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PrecNestedTernaryAfterBarrier(t, a);
        }
    }

    // CompoundAssignInt
    public static partial class CompoundAssignIntKernels
    {

        [GpuDeviceFunction]
        public static double CompoundAssignInt(int t, int[] a)
        {
            int i = t;
            i += 3; i -= 1; i *= 5; i /= 2; i %= 7; i <<= 2; i >>= 1; i &= 0xFF; i |= 0x100; i ^= t;
            byte b = (byte)t;

            b += 250; b *= 3; b >>= 1; b -= 9;
            short s = (short)(t * 1000);
            s *= 40;
            char c = 'a';
            c += (char)t;
            uint u = (uint)t;
            u -= 5;
            long l = int.MaxValue;
            l += t; l <<= 3;
            double d = t;
            d += 0.5; d *= 3; d /= 7;
            double r = i + b + s + c + u + l + d;
            return r;
        }

        [GpuKernel]
        public static void CompoundAssignIntKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int i = t;
            i += 3; i -= 1; i *= 5; i /= 2; i %= 7; i <<= 2; i >>= 1; i &= 0xFF; i |= 0x100; i ^= t;
            byte b = (byte)t;

            b += 250; b *= 3; b >>= 1; b -= 9;
            short s = (short)(t * 1000);
            s *= 40;
            char c = 'a';
            c += (char)t;
            uint u = (uint)t;
            u -= 5;
            long l = int.MaxValue;
            l += t; l <<= 3;
            double d = t;
            d += 0.5; d *= 3; d /= 7;
            double r = i + b + s + c + u + l + d;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double CompoundAssignIntAfterBarrier(int t, int[] a)
        {
            int i = t;
            i += 3; i -= 1; i *= 5; i /= 2; i %= 7; i <<= 2; i >>= 1; i &= 0xFF; i |= 0x100; i ^= t;
            byte b = (byte)t;
            Gpu.SyncThreads();
            b += 250; b *= 3; b >>= 1; b -= 9;
            short s = (short)(t * 1000);
            s *= 40;
            char c = 'a';
            c += (char)t;
            uint u = (uint)t;
            u -= 5;
            long l = int.MaxValue;
            l += t; l <<= 3;
            double d = t;
            d += 0.5; d *= 3; d /= 7;
            double r = i + b + s + c + u + l + d;
            return r;
        }

        [GpuKernel]
        public static void CompoundAssignIntAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CompoundAssignIntAfterBarrier(t, a);
        }
    }

    // CompoundAssignArrayOrder
    public static partial class CompoundAssignArrayOrderKernels
    {

        [GpuDeviceFunction]
        public static int CompoundAssignArrayOrder(int t, int[] a)
        {
            int i = 8 + 2 * t;

            a[i++] += 5;
            a[i] += a[i - 1] * 2;
            a[i--] <<= 1;
            a[i]++;
            --a[i + 1];
            int r = a[8 + 2 * t] * 10000 + a[9 + 2 * t] * 100 + i;
            return r;
        }

        [GpuKernel]
        public static void CompoundAssignArrayOrderKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int i = 8 + 2 * t;

            a[i++] += 5;
            a[i] += a[i - 1] * 2;
            a[i--] <<= 1;
            a[i]++;
            --a[i + 1];
            int r = a[8 + 2 * t] * 10000 + a[9 + 2 * t] * 100 + i;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int CompoundAssignArrayOrderAfterBarrier(int t, int[] a)
        {
            int i = 8 + 2 * t;
            Gpu.SyncThreads();
            a[i++] += 5;
            a[i] += a[i - 1] * 2;
            a[i--] <<= 1;
            a[i]++;
            --a[i + 1];
            int r = a[8 + 2 * t] * 10000 + a[9 + 2 * t] * 100 + i;
            return r;
        }

        [GpuKernel]
        public static void CompoundAssignArrayOrderAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CompoundAssignArrayOrderAfterBarrier(t, a);
        }
    }

    // IncDecForms
    public static partial class IncDecFormsKernels
    {

        [GpuDeviceFunction]
        public static double IncDecForms(int t, int[] a)
        {
            int i = t;
            double r = i++ + ++i;
            r += i-- - --i;
            byte b = 250;

            for (int k = 0; k < t % 10; k++) b++;
            char c = 'y';
            c++;
            c--;
            float f = t * 0.5f;
            f++;
            --f;
            long l = long.MaxValue;
            l++;
            l--;
            r += b + c + f + (l == long.MaxValue ? 1 : 0);
            return r;
        }

        [GpuKernel]
        public static void IncDecFormsKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int i = t;
            double r = i++ + ++i;
            r += i-- - --i;
            byte b = 250;

            for (int k = 0; k < t % 10; k++) b++;
            char c = 'y';
            c++;
            c--;
            float f = t * 0.5f;
            f++;
            --f;
            long l = long.MaxValue;
            l++;
            l--;
            r += b + c + f + (l == long.MaxValue ? 1 : 0);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double IncDecFormsAfterBarrier(int t, int[] a)
        {
            int i = t;
            double r = i++ + ++i;
            r += i-- - --i;
            byte b = 250;
            Gpu.SyncThreads();
            for (int k = 0; k < t % 10; k++) b++;
            char c = 'y';
            c++;
            c--;
            float f = t * 0.5f;
            f++;
            --f;
            long l = long.MaxValue;
            l++;
            l--;
            r += b + c + f + (l == long.MaxValue ? 1 : 0);
            return r;
        }

        [GpuKernel]
        public static void IncDecFormsAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = IncDecFormsAfterBarrier(t, a);
        }
    }

    // EvalOrderCalls
    public static partial class EvalOrderCallsKernels
    {

        [GpuDeviceFunction] private static int Tick(ref int c, int v) { c = c * 10 + v; return v; }
        [GpuDeviceFunction] private static int Pair(int x, int y) { return x * 10 + y; }

        [GpuDeviceFunction]
        public static int EvalOrderCalls(int t, int[] a)
        {
            int c = 0;

            int r = Tick(ref c, 1) + Tick(ref c, 2) * Tick(ref c, 3);
            r += Pair(Tick(ref c, 4), Tick(ref c, 5));
            int[] arr = a;
            int i = 8 + 2 * t;
            arr[i] = i++ + t;
            r += c % 100000 + arr[8 + 2 * t] * 7;
            return r;
        }

        [GpuKernel]
        public static void EvalOrderCallsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int c = 0;

            int r = Tick(ref c, 1) + Tick(ref c, 2) * Tick(ref c, 3);
            r += Pair(Tick(ref c, 4), Tick(ref c, 5));
            int[] arr = a;
            int i = 8 + 2 * t;
            arr[i] = i++ + t;
            r += c % 100000 + arr[8 + 2 * t] * 7;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int EvalOrderCallsAfterBarrier(int t, int[] a)
        {
            int c = 0;
            Gpu.SyncThreads();
            int r = Tick(ref c, 1) + Tick(ref c, 2) * Tick(ref c, 3);
            r += Pair(Tick(ref c, 4), Tick(ref c, 5));
            int[] arr = a;
            int i = 8 + 2 * t;
            arr[i] = i++ + t;
            r += c % 100000 + arr[8 + 2 * t] * 7;
            return r;
        }

        [GpuKernel]
        public static void EvalOrderCallsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = EvalOrderCallsAfterBarrier(t, a);
        }
    }

    // SideEffectFreeStatements
    public static partial class SideEffectFreeStatementsKernels
    {

        [GpuDeviceFunction]
        public static int SideEffectFreeStatements(int t, int[] a)
        {
            int r = t;

            { }
            ;;
            r++;
            (r) = r + 1;
            if (r > 100) { } else { }
            for (int i = 0; i < 0; i++) ;
            while (false) { r = 0; }
            return r;
        }

        [GpuKernel]
        public static void SideEffectFreeStatementsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = t;

            { }
            ;;
            r++;
            (r) = r + 1;
            if (r > 100) { } else { }
            for (int i = 0; i < 0; i++) ;
            while (false) { r = 0; }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SideEffectFreeStatementsAfterBarrier(int t, int[] a)
        {
            int r = t;
            Gpu.SyncThreads();
            { }
            ;;
            r++;
            (r) = r + 1;
            if (r > 100) { } else { }
            for (int i = 0; i < 0; i++) ;
            while (false) { r = 0; }
            return r;
        }

        [GpuKernel]
        public static void SideEffectFreeStatementsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SideEffectFreeStatementsAfterBarrier(t, a);
        }
    }

    // IsOperatorValueType
    public static partial class IsOperatorValueTypeKernels
    {

        [GpuDeviceFunction]
        public static int IsOperatorValueType(int t, int[] a)
        {
            int x = t;

            int r = (x is int ? 1 : 0) + x;
            r += (x is long) ? 100 : 0;
            return r;
        }

        [GpuKernel]
        public static void IsOperatorValueTypeKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int x = t;

            int r = (x is int ? 1 : 0) + x;
            r += (x is long) ? 100 : 0;
            o[t] = r;
        }

        [GpuKernel]
        public static void IsOperatorValueTypeCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = IsOperatorValueType(t, a);
        }
    }
}
