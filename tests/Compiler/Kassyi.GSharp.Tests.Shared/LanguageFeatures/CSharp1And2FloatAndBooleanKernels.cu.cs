#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // FloatArithDouble
    public static partial class FloatArithDoubleKernels
    {

        [GpuDeviceFunction]
        public static double FloatArithDouble(int t, int[] a)
        {
            double x = (t - 16) * 0.5;

            double r = x * x - x;
            r += x % 0.75;
            r += 1.0 / (t - 16);
            r += 0.0 / (t - 17);
            r += x / 4.0 + 100.0 % -7.5;
            return r;
        }

        [GpuKernel]
        public static void FloatArithDoubleKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            double x = (t - 16) * 0.5;

            double r = x * x - x;
            r += x % 0.75;
            r += 1.0 / (t - 16);
            r += 0.0 / (t - 17);
            r += x / 4.0 + 100.0 % -7.5;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double FloatArithDoubleAfterBarrier(int t, int[] a)
        {
            double x = (t - 16) * 0.5;
            Gpu.SyncThreads();
            double r = x * x - x;
            r += x % 0.75;
            r += 1.0 / (t - 16);
            r += 0.0 / (t - 17);
            r += x / 4.0 + 100.0 % -7.5;
            return r;
        }

        [GpuKernel]
        public static void FloatArithDoubleAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = FloatArithDoubleAfterBarrier(t, a);
        }
    }

    // RelationalFloat
    public static partial class RelationalFloatKernels
    {

        [GpuDeviceFunction]
        public static int RelationalFloat(int t, int[] a)
        {
            double x = t == 5 ? double.NaN : (t == 6 ? double.PositiveInfinity : t - 16.5);
            float f = t == 7 ? float.NaN : (t == 8 ? float.NegativeInfinity : (t - 16) * 0.5f);

            int r = (x < 0 ? 1 : 0) | (x == x ? 2 : 0) | (x != x ? 4 : 0) | (!(x >= 0) ? 8 : 0) | (x <= 100 ? 16 : 0);
            r |= (f < 0 ? 32 : 0) | (f == f ? 64 : 0) | (f != f ? 128 : 0) | (!(f > 0) ? 256 : 0) | (x > f ? 512 : 0) | (x > double.MaxValue ? 1024 : 0) | (f < float.MinValue ? 2048 : 0);
            return r;
        }

        [GpuKernel]
        public static void RelationalFloatKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            double x = t == 5 ? double.NaN : (t == 6 ? double.PositiveInfinity : t - 16.5);
            float f = t == 7 ? float.NaN : (t == 8 ? float.NegativeInfinity : (t - 16) * 0.5f);

            int r = (x < 0 ? 1 : 0) | (x == x ? 2 : 0) | (x != x ? 4 : 0) | (!(x >= 0) ? 8 : 0) | (x <= 100 ? 16 : 0);
            r |= (f < 0 ? 32 : 0) | (f == f ? 64 : 0) | (f != f ? 128 : 0) | (!(f > 0) ? 256 : 0) | (x > f ? 512 : 0) | (x > double.MaxValue ? 1024 : 0) | (f < float.MinValue ? 2048 : 0);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int RelationalFloatAfterBarrier(int t, int[] a)
        {
            double x = t == 5 ? double.NaN : (t == 6 ? double.PositiveInfinity : t - 16.5);
            float f = t == 7 ? float.NaN : (t == 8 ? float.NegativeInfinity : (t - 16) * 0.5f);
            Gpu.SyncThreads();
            int r = (x < 0 ? 1 : 0) | (x == x ? 2 : 0) | (x != x ? 4 : 0) | (!(x >= 0) ? 8 : 0) | (x <= 100 ? 16 : 0);
            r |= (f < 0 ? 32 : 0) | (f == f ? 64 : 0) | (f != f ? 128 : 0) | (!(f > 0) ? 256 : 0) | (x > f ? 512 : 0) | (x > double.MaxValue ? 1024 : 0) | (f < float.MinValue ? 2048 : 0);
            return r;
        }

        [GpuKernel]
        public static void RelationalFloatAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = RelationalFloatAfterBarrier(t, a);
        }
    }

    // LogicalShortCircuit
    public static partial class LogicalShortCircuitKernels
    {

        [GpuDeviceFunction]
        public static int LogicalShortCircuit(int t, int[] a)
        {
            int c = 0;

            bool b = (t > 5 && ++c > 0) || (++c > 100);
            bool b2 = (t & 1) == 0 | (++c > 0);
            bool b3 = (t > 8) & (c++ > 5);
            bool b4 = (t > 8) ^ b2;
            int r = c * 10 + (b ? 1 : 0) + (b2 ? 2 : 0) + (b3 ? 4 : 0) + (b4 ? 8 : 0) + (!b ? 16 : 0);
            return r;
        }

        [GpuKernel]
        public static void LogicalShortCircuitKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int c = 0;

            bool b = (t > 5 && ++c > 0) || (++c > 100);
            bool b2 = (t & 1) == 0 | (++c > 0);
            bool b3 = (t > 8) & (c++ > 5);
            bool b4 = (t > 8) ^ b2;
            int r = c * 10 + (b ? 1 : 0) + (b2 ? 2 : 0) + (b3 ? 4 : 0) + (b4 ? 8 : 0) + (!b ? 16 : 0);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int LogicalShortCircuitAfterBarrier(int t, int[] a)
        {
            int c = 0;
            Gpu.SyncThreads();
            bool b = (t > 5 && ++c > 0) || (++c > 100);
            bool b2 = (t & 1) == 0 | (++c > 0);
            bool b3 = (t > 8) & (c++ > 5);
            bool b4 = (t > 8) ^ b2;
            int r = c * 10 + (b ? 1 : 0) + (b2 ? 2 : 0) + (b3 ? 4 : 0) + (b4 ? 8 : 0) + (!b ? 16 : 0);
            return r;
        }

        [GpuKernel]
        public static void LogicalShortCircuitAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = LogicalShortCircuitAfterBarrier(t, a);
        }
    }

    // BoolCompound
    public static partial class BoolCompoundKernels
    {

        [GpuDeviceFunction]
        public static int BoolCompound(int t, int[] a)
        {
            bool b = t > 3;

            b &= (t & 1) == 0;
            b |= t > 20;
            b ^= true;
            int r = b ? 1 : 0;
            return r;
        }

        [GpuKernel]
        public static void BoolCompoundKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            bool b = t > 3;

            b &= (t & 1) == 0;
            b |= t > 20;
            b ^= true;
            int r = b ? 1 : 0;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int BoolCompoundAfterBarrier(int t, int[] a)
        {
            bool b = t > 3;
            Gpu.SyncThreads();
            b &= (t & 1) == 0;
            b |= t > 20;
            b ^= true;
            int r = b ? 1 : 0;
            return r;
        }

        [GpuKernel]
        public static void BoolCompoundAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = BoolCompoundAfterBarrier(t, a);
        }
    }

    // PrecShiftBitwise
    public static partial class PrecShiftBitwiseKernels
    {

        [GpuDeviceFunction]
        public static int PrecShiftBitwise(int t, int[] a)
        {

            int r = 1 + 2 * 3 - 4 / 2 % 3 << 1 & 7 | 8 ^ t;
            return r;
        }

        [GpuKernel]
        public static void PrecShiftBitwiseKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = 1 + 2 * 3 - 4 / 2 % 3 << 1 & 7 | 8 ^ t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PrecShiftBitwiseAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = 1 + 2 * 3 - 4 / 2 % 3 << 1 & 7 | 8 ^ t;
            return r;
        }

        [GpuKernel]
        public static void PrecShiftBitwiseAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PrecShiftBitwiseAfterBarrier(t, a);
        }
    }
}
