#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // CommentsAndEscapes
    public static partial class CommentsAndEscapesKernels
    {

        [GpuDeviceFunction]
        public static int CommentsAndEscapes(int t, int[] a)
        {
            int r = t; // trailing comment ends with backslash \
            r += 1;
            /* block /* not nested */
            r += /* inline */ 2;
            /// <summary>doc comment inside a body</summary>

            r += '?' + '\\' + "//".Length + "/*".Length;
            return r;
        }

        [GpuKernel]
        public static void CommentsAndEscapesKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = t; // trailing comment ends with backslash \
            r += 1;
            /* block /* not nested */
            r += /* inline */ 2;
            /// <summary>doc comment inside a body</summary>

            r += '?' + '\\' + "//".Length + "/*".Length;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int CommentsAndEscapesAfterBarrier(int t, int[] a)
        {
            int r = t; // trailing comment ends with backslash \
            r += 1;
            /* block /* not nested */
            r += /* inline */ 2;
            /// <summary>doc comment inside a body</summary>
            Gpu.SyncThreads();
            r += '?' + '\\' + "//".Length + "/*".Length;
            return r;
        }

        [GpuKernel]
        public static void CommentsAndEscapesAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CommentsAndEscapesAfterBarrier(t, a);
        }
    }

    // LiteralsChar
    public static partial class LiteralsCharKernels
    {

        [GpuDeviceFunction]
        public static int LiteralsChar(int t, int[] a)
        {
            int r = 'a' + '\n' + '\\' + '\'' + '\x41' + '\u00e9' + '\0' + '\uFFFF' + '"' + '?' + '\t' + '\r';

            r += t;
            return r;
        }

        [GpuKernel]
        public static void LiteralsCharKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 'a' + '\n' + '\\' + '\'' + '\x41' + '\u00e9' + '\0' + '\uFFFF' + '"' + '?' + '\t' + '\r';

            r += t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int LiteralsCharAfterBarrier(int t, int[] a)
        {
            int r = 'a' + '\n' + '\\' + '\'' + '\x41' + '\u00e9' + '\0' + '\uFFFF' + '"' + '?' + '\t' + '\r';
            Gpu.SyncThreads();
            r += t;
            return r;
        }

        [GpuKernel]
        public static void LiteralsCharAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = LiteralsCharAfterBarrier(t, a);
        }
    }

    // LiteralsFloat
    public static partial class LiteralsFloatKernels
    {

        [GpuDeviceFunction]
        public static double LiteralsFloat(int t, int[] a)
        {
            double r = 1.5f + .5 + 1e3 + 1E-3 + 1d + 2f + 0.1f + 1.0e+2f + 16777217f + 0.1 + 1e-310;

            r += t;
            return r;
        }

        [GpuKernel]
        public static void LiteralsFloatKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            double r = 1.5f + .5 + 1e3 + 1E-3 + 1d + 2f + 0.1f + 1.0e+2f + 16777217f + 0.1 + 1e-310;

            r += t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double LiteralsFloatAfterBarrier(int t, int[] a)
        {
            double r = 1.5f + .5 + 1e3 + 1E-3 + 1d + 2f + 0.1f + 1.0e+2f + 16777217f + 0.1 + 1e-310;
            Gpu.SyncThreads();
            r += t;
            return r;
        }

        [GpuKernel]
        public static void LiteralsFloatAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = LiteralsFloatAfterBarrier(t, a);
        }
    }

    // LiteralsInteger
    public static partial class LiteralsIntegerKernels
    {

        [GpuDeviceFunction]
        public static long LiteralsInteger(int t, int[] a)
        {
            long r = 0xFFFFFFFF;
            r += 2147483648;
            r += -2147483648;
            r += 0x7FFFFFFFFFFFFFFF;
            r += -9223372036854775808L;
            ulong one = 1UL;
            r += (long)(one << 63);
            ulong allOnes = 0xFFFFFFFFFFFFFFFFUL;
            r += (long)allOnes;
            r += 0Xff + 0x1u + 1U + 1L + 1l + (long)1UL + (long)1ul + (long)1Lu;

            r += t;
            return r;
        }

        [GpuKernel]
        public static void LiteralsIntegerKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            long r = 0xFFFFFFFF;
            r += 2147483648;
            r += -2147483648;
            r += 0x7FFFFFFFFFFFFFFF;
            r += -9223372036854775808L;
            ulong one = 1UL;
            r += (long)(one << 63);
            ulong allOnes = 0xFFFFFFFFFFFFFFFFUL;
            r += (long)allOnes;
            r += 0Xff + 0x1u + 1U + 1L + 1l + (long)1UL + (long)1ul + (long)1Lu;

            r += t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static long LiteralsIntegerAfterBarrier(int t, int[] a)
        {
            long r = 0xFFFFFFFF;
            r += 2147483648;
            r += -2147483648;
            r += 0x7FFFFFFFFFFFFFFF;
            r += -9223372036854775808L;
            ulong one = 1UL;
            r += (long)(one << 63);
            ulong allOnes = 0xFFFFFFFFFFFFFFFFUL;
            r += (long)allOnes;
            r += 0Xff + 0x1u + 1U + 1L + 1l + (long)1UL + (long)1ul + (long)1Lu;
            Gpu.SyncThreads();
            r += t;
            return r;
        }

        [GpuKernel]
        public static void LiteralsIntegerAfterBarrierKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = LiteralsIntegerAfterBarrier(t, a);
        }
    }

    // ConstFolding
    public static partial class ConstFoldingKernels
    {

        private const int A = 3 * 4 + 1;
        private const long B = A * 1000000000L;
        private const uint C = uint.MaxValue;
        private const double D = A / 2 + A / 2.0;
        private const char E = (char)(A + 'a');
        private const bool F = A > 10 && B > 0;

        [GpuDeviceFunction]
        public static double ConstFolding(int t, int[] a)
        {

            double r = (int)(B % 1000) + (long)C + D + E + (F ? 1 : 2) + t;
            return r;
        }

        [GpuKernel]
        public static void ConstFoldingKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;

            double r = (int)(B % 1000) + (long)C + D + E + (F ? 1 : 2) + t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double ConstFoldingAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            double r = (int)(B % 1000) + (long)C + D + E + (F ? 1 : 2) + t;
            return r;
        }

        [GpuKernel]
        public static void ConstFoldingAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ConstFoldingAfterBarrier(t, a);
        }
    }

    // SizeofDefaultTypeof
    public static partial class SizeofDefaultTypeofKernels
    {

        [GpuDeviceFunction]
        public static int SizeofDefaultTypeof(int t, int[] a)
        {

            int r = sizeof(int) + sizeof(long) * 10 + sizeof(char) * 100 + sizeof(bool) * 1000 + sizeof(double) * 10000 + sizeof(byte) + t;
            r += default(int) + (int)default(long) + (default(bool) ? 1 : 2) + (int)default(double);
            return r;
        }

        [GpuKernel]
        public static void SizeofDefaultTypeofKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = sizeof(int) + sizeof(long) * 10 + sizeof(char) * 100 + sizeof(bool) * 1000 + sizeof(double) * 10000 + sizeof(byte) + t;
            r += default(int) + (int)default(long) + (default(bool) ? 1 : 2) + (int)default(double);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int SizeofDefaultTypeofAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = sizeof(int) + sizeof(long) * 10 + sizeof(char) * 100 + sizeof(bool) * 1000 + sizeof(double) * 10000 + sizeof(byte) + t;
            r += default(int) + (int)default(long) + (default(bool) ? 1 : 2) + (int)default(double);
            return r;
        }

        [GpuKernel]
        public static void SizeofDefaultTypeofAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = SizeofDefaultTypeofAfterBarrier(t, a);
        }
    }
}
