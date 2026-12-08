#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // SiblingScopes
    public static partial class SiblingScopesKernels
    {

        [GpuDeviceFunction]
        public static int SiblingScopes(int t, int[] a)
        {
            const int K = 5;
            int r = K * t;

            { int x = 1; r += x; }
            { int x = 2; r += x; { int y = x * 3; r += y; } }
            ;
            int p = 1, q = p + 1, z;
            z = q + p;
            r += z;
            return r;
        }

        [GpuKernel]
        public static void SiblingScopesKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            const int K = 5;
            int r = K * t;

            { int x = 1; r += x; }
            { int x = 2; r += x; { int y = x * 3; r += y; } }
            ;
            int p = 1, q = p + 1, z;
            z = q + p;
            r += z;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SiblingScopesAfterBarrier(int t, int[] a)
        {
            const int K = 5;
            int r = K * t;
            Gpu.SyncThreads();
            { int x = 1; r += x; }
            { int x = 2; r += x; { int y = x * 3; r += y; } }
            ;
            int p = 1, q = p + 1, z;
            z = q + p;
            r += z;
            return r;
        }

        [GpuKernel]
        public static void SiblingScopesAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SiblingScopesAfterBarrier(t, a);
        }
    }

    // ThrowNotTaken
    public static partial class ThrowNotTakenKernels
    {

        [GpuDeviceFunction]
        public static int ThrowNotTaken(int t, int[] a)
        {
            int r = t;

            if (t > 1000) throw new System.InvalidOperationException("never");
            r += a[2];
            return r;
        }

        [GpuKernel]
        public static void ThrowNotTakenKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = t;

            if (t > 1000) throw new System.InvalidOperationException("never");
            r += a[2];
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ThrowNotTakenAfterBarrier(int t, int[] a)
        {
            int r = t;
            Gpu.SyncThreads();
            if (t > 1000) throw new System.InvalidOperationException("never");
            r += a[2];
            return r;
        }

        [GpuKernel]
        public static void ThrowNotTakenAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ThrowNotTakenAfterBarrier(t, a);
        }
    }

    // ForMultiPart
    public static partial class ForMultiPartKernels
    {

        [GpuDeviceFunction]
        public static int ForMultiPart(int t, int[] a)
        {
            int r = 0;

            for (int i = 0, j = t; i < j; i++, j--) r += j - i;
            int k = t;
            for (; k < 40; k += 7) r++;
            for (;;) { if (++r > 100) break; }
            return r;
        }

        [GpuKernel]
        public static void ForMultiPartKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            for (int i = 0, j = t; i < j; i++, j--) r += j - i;
            int k = t;
            for (; k < 40; k += 7) r++;
            for (;;) { if (++r > 100) break; }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ForMultiPartAfterBarrier(int t, int[] a)
        {
            int r = 0;
            Gpu.SyncThreads();
            for (int i = 0, j = t; i < j; i++, j--) r += j - i;
            int k = t;
            for (; k < 40; k += 7) r++;
            for (;;) { if (++r > 100) break; }
            return r;
        }

        [GpuKernel]
        public static void ForMultiPartAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ForMultiPartAfterBarrier(t, a);
        }
    }

    // NestedBreakContinue
    public static partial class NestedBreakContinueKernels
    {

        [GpuDeviceFunction]
        public static int NestedBreakContinue(int t, int[] a)
        {
            int r = 0;

            for (int i = 0; i < 4; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    if (j == 2) continue;
                    if (j > (t & 3)) break;
                    r += i * 10 + j;
                }
                if (i == 2) break;
            }
            return r;
        }

        [GpuKernel]
        public static void NestedBreakContinueKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            for (int i = 0; i < 4; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    if (j == 2) continue;
                    if (j > (t & 3)) break;
                    r += i * 10 + j;
                }
                if (i == 2) break;
            }
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NestedBreakContinueAfterBarrier(int t, int[] a)
        {
            int r = 0;
            Gpu.SyncThreads();
            for (int i = 0; i < 4; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    if (j == 2) continue;
                    if (j > (t & 3)) break;
                    r += i * 10 + j;
                }
                if (i == 2) break;
            }
            return r;
        }

        [GpuKernel]
        public static void NestedBreakContinueAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NestedBreakContinueAfterBarrier(t, a);
        }
    }

    // GotoLabels
    public static partial class GotoLabelsKernels
    {

        [GpuDeviceFunction]
        public static int GotoLabels(int t, int[] a)
        {
            int r = 0;
            int i = 0;
            loop:
            if (i < t) { r += i; i++; goto loop; }

            goto skip;
            r = -1;
            skip:
            r += 5;
            for (int p = 0; p < 5; p++)
                for (int q = 0; q < 5; q++)
                    if (p * q == t % 7 + 3) goto found;
            r += 1000;
            goto end;
            found:
            r += 2000;
            end: ;
            return r;
        }

        [GpuKernel]
        public static void GotoLabelsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;
            int i = 0;
            loop:
            if (i < t) { r += i; i++; goto loop; }

            goto skip;
            r = -1;
            skip:
            r += 5;
            for (int p = 0; p < 5; p++)
                for (int q = 0; q < 5; q++)
                    if (p * q == t % 7 + 3) goto found;
            r += 1000;
            goto end;
            found:
            r += 2000;
            end: ;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int GotoLabelsAfterBarrier(int t, int[] a)
        {
            int r = 0;
            int i = 0;
            loop:
            if (i < t) { r += i; i++; goto loop; }
            Gpu.SyncThreads();
            goto skip;
            r = -1;
            skip:
            r += 5;
            for (int p = 0; p < 5; p++)
                for (int q = 0; q < 5; q++)
                    if (p * q == t % 7 + 3) goto found;
            r += 1000;
            goto end;
            found:
            r += 2000;
            end: ;
            return r;
        }

        [GpuKernel]
        public static void GotoLabelsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = GotoLabelsAfterBarrier(t, a);
        }
    }
}
