#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // SwitchBool
    public static partial class SwitchBoolKernels
    {

        [GpuDeviceFunction]
        public static int SwitchBool(int t, int[] a)
        {
            bool b = t % 3 != 0;
            int r = 0;

            switch (b)
            {
                case true: r = 7; break;
                case false: r = -7; break;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchBoolKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            bool b = t % 3 != 0;
            int r = 0;

            switch (b)
            {
                case true: r = 7; break;
                case false: r = -7; break;
            }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SwitchBoolAfterBarrier(int t, int[] a)
        {
            bool b = t % 3 != 0;
            int r = 0;
            Gpu.SyncThreads();
            switch (b)
            {
                case true: r = 7; break;
                case false: r = -7; break;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchBoolAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SwitchBoolAfterBarrier(t, a);
        }
    }

    // SwitchULong
    public static partial class SwitchULongKernels
    {

        [GpuDeviceFunction]
        public static int SwitchULong(int t, int[] a)
        {
            ulong v = ulong.MaxValue - (ulong)(t % 3);
            int r = 0;

            switch (v)
            {
                case ulong.MaxValue: r = 1; break;
                case ulong.MaxValue - 1: r = 2; break;
                default: r = 3; break;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchULongKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            ulong v = ulong.MaxValue - (ulong)(t % 3);
            int r = 0;

            switch (v)
            {
                case ulong.MaxValue: r = 1; break;
                case ulong.MaxValue - 1: r = 2; break;
                default: r = 3; break;
            }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SwitchULongAfterBarrier(int t, int[] a)
        {
            ulong v = ulong.MaxValue - (ulong)(t % 3);
            int r = 0;
            Gpu.SyncThreads();
            switch (v)
            {
                case ulong.MaxValue: r = 1; break;
                case ulong.MaxValue - 1: r = 2; break;
                default: r = 3; break;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchULongAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SwitchULongAfterBarrier(t, a);
        }
    }

    // SwitchDefaultMiddle
    public static partial class SwitchDefaultMiddleKernels
    {

        [GpuDeviceFunction]
        public static int SwitchDefaultMiddle(int t, int[] a)
        {
            int v = t % 4;
            int r = 0;

            switch (v)
            {
                case 1: r = 1; break;
                default: r = 9; break;
                case 2: r = 2; break;
            }
            switch (v) { }
            switch (v) { default: r += 50; break; }
            return r;
        }

        [GpuKernel]
        public static void SwitchDefaultMiddleKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int v = t % 4;
            int r = 0;

            switch (v)
            {
                case 1: r = 1; break;
                default: r = 9; break;
                case 2: r = 2; break;
            }
            switch (v) { }
            switch (v) { default: r += 50; break; }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SwitchDefaultMiddleAfterBarrier(int t, int[] a)
        {
            int v = t % 4;
            int r = 0;
            Gpu.SyncThreads();
            switch (v)
            {
                case 1: r = 1; break;
                default: r = 9; break;
                case 2: r = 2; break;
            }
            switch (v) { }
            switch (v) { default: r += 50; break; }
            return r;
        }

        [GpuKernel]
        public static void SwitchDefaultMiddleAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SwitchDefaultMiddleAfterBarrier(t, a);
        }
    }

    // SwitchNoBreakReturnLast
    public static partial class SwitchNoBreakReturnLastKernels
    {

        [GpuDeviceFunction]
        public static int SwitchNoBreakReturnLast(int t, int[] a)
        {
            int r = 0;
            for (int i = 0; i < 3; i++)
            {
                switch (t % 3)
                {
                    case 0: r += 1; continue;
                    case 1: r += 10; goto done;
                    default: r += 100; break;
                }
                r += 1000;
            }
            done:
            r += 5;

            r += 6;
            return r;
        }

        [GpuKernel]
        public static void SwitchNoBreakReturnLastKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;
            for (int i = 0; i < 3; i++)
            {
                switch (t % 3)
                {
                    case 0: r += 1; continue;
                    case 1: r += 10; goto done;
                    default: r += 100; break;
                }
                r += 1000;
            }
            done:
            r += 5;

            r += 6;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SwitchNoBreakReturnLastAfterBarrier(int t, int[] a)
        {
            int r = 0;
            for (int i = 0; i < 3; i++)
            {
                switch (t % 3)
                {
                    case 0: r += 1; continue;
                    case 1: r += 10; goto done;
                    default: r += 100; break;
                }
                r += 1000;
            }
            done:
            r += 5;
            Gpu.SyncThreads();
            r += 6;
            return r;
        }

        [GpuKernel]
        public static void SwitchNoBreakReturnLastAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SwitchNoBreakReturnLastAfterBarrier(t, a);
        }
    }

    // SwitchLoopContinue
    public static partial class SwitchLoopContinueKernels
    {

        [GpuDeviceFunction]
        public static int SwitchLoopContinue(int t, int[] a)
        {
            int r = 0;

            for (int i = 0; i < 4; i++)
            {
                switch ((t + i) % 3)
                {
                    case 0: continue;
                    case 1: r += i; break;
                    default: r += 100; break;
                }
                r += 1000;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchLoopContinueKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            for (int i = 0; i < 4; i++)
            {
                switch ((t + i) % 3)
                {
                    case 0: continue;
                    case 1: r += i; break;
                    default: r += 100; break;
                }
                r += 1000;
            }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SwitchLoopContinueAfterBarrier(int t, int[] a)
        {
            int r = 0;
            Gpu.SyncThreads();
            for (int i = 0; i < 4; i++)
            {
                switch ((t + i) % 3)
                {
                    case 0: continue;
                    case 1: r += i; break;
                    default: r += 100; break;
                }
                r += 1000;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchLoopContinueAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SwitchLoopContinueAfterBarrier(t, a);
        }
    }

    public enum Color { Red, Green = 5, Blue }

    // SwitchEnum
    public static partial class SwitchEnumKernels
    {

        [GpuDeviceFunction]
        public static int SwitchEnum(int t, int[] a)
        {
            int k = t % 4;
            Color c = (Color)(k == 0 ? 0 : k == 1 ? 5 : k == 2 ? 6 : 77);
            int r = 0;

            switch (c)
            {
                case Color.Red: r = 1; break;
                case Color.Green: r = 2; break;
                case Color.Blue: r = 3; break;
                default: r = 4; break;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchEnumKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int k = t % 4;
            Color c = (Color)(k == 0 ? 0 : k == 1 ? 5 : k == 2 ? 6 : 77);
            int r = 0;

            switch (c)
            {
                case Color.Red: r = 1; break;
                case Color.Green: r = 2; break;
                case Color.Blue: r = 3; break;
                default: r = 4; break;
            }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SwitchEnumAfterBarrier(int t, int[] a)
        {
            int k = t % 4;
            Color c = (Color)(k == 0 ? 0 : k == 1 ? 5 : k == 2 ? 6 : 77);
            int r = 0;
            Gpu.SyncThreads();
            switch (c)
            {
                case Color.Red: r = 1; break;
                case Color.Green: r = 2; break;
                case Color.Blue: r = 3; break;
                default: r = 4; break;
            }
            return r;
        }

        [GpuKernel]
        public static void SwitchEnumAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SwitchEnumAfterBarrier(t, a);
        }
    }

    // A switch section that ends in throw, reached by every thread when the first input is 1
    public static partial class SwitchThrowSectionKernels
    {
        [GpuKernel]
        public static void SwitchThrowSectionKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            switch (a[0])
            {
                case 1:
                    throw new System.InvalidOperationException("section");
                default:
                    o[t] = t + 1;
                    break;
            }
        }
    }
}
