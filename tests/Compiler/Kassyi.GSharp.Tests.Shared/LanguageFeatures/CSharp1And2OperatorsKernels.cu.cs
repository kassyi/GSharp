#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // IntegerPromotion
    public static partial class IntegerPromotionKernels
    {

        [GpuDeviceFunction]
        public static long IntegerPromotion(int t, int[] a)
        {
            byte x = (byte)(200 + t % 5), y = 100;

            long r = x + y;
            short s = 30000;
            r += s + s;
            ushort us = 65535;
            r += us + 1;
            sbyte sb = -128;
            r += -sb;
            r += (byte)(x + y);
            char c = 'z';
            r += c + 1;
            uint u = 5;
            r += (int)(u - 10);
            long q = u - 10;
            r += q;
            r += x << 24;
            r += (long)(uint)(x << 24);
            return r;
        }

        [GpuKernel]
        public static void IntegerPromotionKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            byte x = (byte)(200 + t % 5), y = 100;

            long r = x + y;
            short s = 30000;
            r += s + s;
            ushort us = 65535;
            r += us + 1;
            sbyte sb = -128;
            r += -sb;
            r += (byte)(x + y);
            char c = 'z';
            r += c + 1;
            uint u = 5;
            r += (int)(u - 10);
            long q = u - 10;
            r += q;
            r += x << 24;
            r += (long)(uint)(x << 24);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static long IntegerPromotionAfterBarrier(int t, int[] a)
        {
            byte x = (byte)(200 + t % 5), y = 100;
            Gpu.SyncThreads();
            long r = x + y;
            short s = 30000;
            r += s + s;
            ushort us = 65535;
            r += us + 1;
            sbyte sb = -128;
            r += -sb;
            r += (byte)(x + y);
            char c = 'z';
            r += c + 1;
            uint u = 5;
            r += (int)(u - 10);
            long q = u - 10;
            r += q;
            r += x << 24;
            r += (long)(uint)(x << 24);
            return r;
        }

        [GpuKernel]
        public static void IntegerPromotionAfterBarrierKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = IntegerPromotionAfterBarrier(t, a);
        }
    }

    // UintUlongArith
    public static partial class UintUlongArithKernels
    {

        [GpuDeviceFunction]
        public static double UintUlongArith(int t, int[] a)
        {
            uint u = (uint)t;

            double r = u - 5;
            ulong ul = ulong.MaxValue / (ulong)(t + 1);
            r += ul;
            r += (double)(ul * 3);
            r += (float)(uint.MaxValue - u) != (double)(uint.MaxValue - u) ? 1e19 : 0;
            r += u * 3000000000u;
            return r;
        }

        [GpuKernel]
        public static void UintUlongArithKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            uint u = (uint)t;

            double r = u - 5;
            ulong ul = ulong.MaxValue / (ulong)(t + 1);
            r += ul;
            r += (double)(ul * 3);
            r += (float)(uint.MaxValue - u) != (double)(uint.MaxValue - u) ? 1e19 : 0;
            r += u * 3000000000u;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double UintUlongArithAfterBarrier(int t, int[] a)
        {
            uint u = (uint)t;
            Gpu.SyncThreads();
            double r = u - 5;
            ulong ul = ulong.MaxValue / (ulong)(t + 1);
            r += ul;
            r += (double)(ul * 3);
            r += (float)(uint.MaxValue - u) != (double)(uint.MaxValue - u) ? 1e19 : 0;
            r += u * 3000000000u;
            return r;
        }

        [GpuKernel]
        public static void UintUlongArithAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UintUlongArithAfterBarrier(t, a);
        }
    }

    // UnaryOps
    public static partial class UnaryOpsKernels
    {

        [GpuDeviceFunction]
        public static int UnaryOps(int t, int[] a)
        {
            int m = a[3];

            int r = -t + +t - ~t + (t == 0 ? 0 : 1);
            r += -m;
            r += ~m;
            bool b = !(t > 3);
            r += b ? 1000 : 2000;
            uint u = (uint)t;
            r += (int)-(long)u;
            return r;
        }

        [GpuKernel]
        public static void UnaryOpsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int m = a[3];

            int r = -t + +t - ~t + (t == 0 ? 0 : 1);
            r += -m;
            r += ~m;
            bool b = !(t > 3);
            r += b ? 1000 : 2000;
            uint u = (uint)t;
            r += (int)-(long)u;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int UnaryOpsAfterBarrier(int t, int[] a)
        {
            int m = a[3];
            Gpu.SyncThreads();
            int r = -t + +t - ~t + (t == 0 ? 0 : 1);
            r += -m;
            r += ~m;
            bool b = !(t > 3);
            r += b ? 1000 : 2000;
            uint u = (uint)t;
            r += (int)-(long)u;
            return r;
        }

        [GpuKernel]
        public static void UnaryOpsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnaryOpsAfterBarrier(t, a);
        }
    }

    // SignedOverflowLoop
    public static partial class SignedOverflowLoopKernels
    {

        [GpuDeviceFunction]
        public static int SignedOverflowLoop(int t, int[] a)
        {
            int r = 0;
            int i = int.MaxValue - 3 - (t & 3);

            for (; i > 0; i++) r++;
            int j = int.MinValue + (t & 3);
            while (j < 0) { j--; r += 10; }
            return r;
        }

        [GpuKernel]
        public static void SignedOverflowLoopKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;
            int i = int.MaxValue - 3 - (t & 3);

            for (; i > 0; i++) r++;
            int j = int.MinValue + (t & 3);
            while (j < 0) { j--; r += 10; }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SignedOverflowLoopAfterBarrier(int t, int[] a)
        {
            int r = 0;
            int i = int.MaxValue - 3 - (t & 3);
            Gpu.SyncThreads();
            for (; i > 0; i++) r++;
            int j = int.MinValue + (t & 3);
            while (j < 0) { j--; r += 10; }
            return r;
        }

        [GpuKernel]
        public static void SignedOverflowLoopAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SignedOverflowLoopAfterBarrier(t, a);
        }
    }

    // BitwiseOps
    public static partial class BitwiseOpsKernels
    {

        [GpuDeviceFunction]
        public static long BitwiseOps(int t, int[] a)
        {
            int x = a[2] + t;

            long r = (x & t) | (a[4] ^ ~t);
            uint u = (uint)a[3] + (uint)t;
            r += u & 0xF0F0F0F0u | ~u;
            long l = (long)a[4] * 3 + t;
            r += l ^ ~l & 0x7FFFFFFFFFFFFFFFL;
            ulong ul = ulong.MaxValue - (ulong)t;
            r += (long)(ul ^ 0xFFFFUL);
            byte b = (byte)(t * 9);
            r += (b & (byte)0xF0) + (b | (byte)0x0F) + (~b);
            return r;
        }

        [GpuKernel]
        public static void BitwiseOpsKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int x = a[2] + t;

            long r = (x & t) | (a[4] ^ ~t);
            uint u = (uint)a[3] + (uint)t;
            r += u & 0xF0F0F0F0u | ~u;
            long l = (long)a[4] * 3 + t;
            r += l ^ ~l & 0x7FFFFFFFFFFFFFFFL;
            ulong ul = ulong.MaxValue - (ulong)t;
            r += (long)(ul ^ 0xFFFFUL);
            byte b = (byte)(t * 9);
            r += (b & (byte)0xF0) + (b | (byte)0x0F) + (~b);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static long BitwiseOpsAfterBarrier(int t, int[] a)
        {
            int x = a[2] + t;
            Gpu.SyncThreads();
            long r = (x & t) | (a[4] ^ ~t);
            uint u = (uint)a[3] + (uint)t;
            r += u & 0xF0F0F0F0u | ~u;
            long l = (long)a[4] * 3 + t;
            r += l ^ ~l & 0x7FFFFFFFFFFFFFFFL;
            ulong ul = ulong.MaxValue - (ulong)t;
            r += (long)(ul ^ 0xFFFFUL);
            byte b = (byte)(t * 9);
            r += (b & (byte)0xF0) + (b | (byte)0x0F) + (~b);
            return r;
        }

        [GpuKernel]
        public static void BitwiseOpsAfterBarrierKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = BitwiseOpsAfterBarrier(t, a);
        }
    }

    // CharArith
    public static partial class CharArithKernels
    {

        [GpuDeviceFunction]
        public static int CharArith(int t, int[] a)
        {
            char c = 'a';

            c++;
            int r = c + t;
            r += (char)(c + 1) > 'b' ? 1 : 0;
            r += c == 'b' ? 100 : 0;
            c = (char)(c + t);
            r += c;
            return r;
        }

        [GpuKernel]
        public static void CharArithKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            char c = 'a';

            c++;
            int r = c + t;
            r += (char)(c + 1) > 'b' ? 1 : 0;
            r += c == 'b' ? 100 : 0;
            c = (char)(c + t);
            r += c;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int CharArithAfterBarrier(int t, int[] a)
        {
            char c = 'a';
            Gpu.SyncThreads();
            c++;
            int r = c + t;
            r += (char)(c + 1) > 'b' ? 1 : 0;
            r += c == 'b' ? 100 : 0;
            c = (char)(c + t);
            r += c;
            return r;
        }

        [GpuKernel]
        public static void CharArithAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CharArithAfterBarrier(t, a);
        }
    }
}
