#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    public unsafe partial struct Buf1 { public fixed int V[8]; public int Tag; }

    // FixedSizeBufferLocal
    public static unsafe partial class FixedSizeBufferLocalKernels
    {

        [GpuDeviceFunction]
        public static int FixedSizeBufferLocal(int t, int[] a)
        {
            Buf1 b = new Buf1();
            for (int i = 0; i < 8; i++) b.V[i] = i * t;
            b.Tag = 3;

            int r = b.V[t & 7] + b.V[7] + b.Tag;
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferLocalKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Buf1 b = new Buf1();
            for (int i = 0; i < 8; i++) b.V[i] = i * t;
            b.Tag = 3;

            int r = b.V[t & 7] + b.V[7] + b.Tag;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int FixedSizeBufferLocalAfterBarrier(int t, int[] a)
        {
            Buf1 b = new Buf1();
            for (int i = 0; i < 8; i++) b.V[i] = i * t;
            b.Tag = 3;
            Gpu.SyncThreads();
            int r = b.V[t & 7] + b.V[7] + b.Tag;
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferLocalAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = FixedSizeBufferLocalAfterBarrier(t, a);
        }
    }

    public unsafe partial struct Buf3 { public fixed int V[4]; }

    // FixedSizeBufferFixedStmt
    public static unsafe partial class FixedSizeBufferFixedStmtKernels
    {

        [GpuDeviceFunction]
        public static int FixedSizeBufferFixedStmt(int t, int[] a)
        {
            Buf3 b = new Buf3();
            int r = 0;

            int* p = b.V;
            for (int i = 0; i < 4; i++) p[i] = i + t;
            r += b.V[0] + b.V[3];
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferFixedStmtKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Buf3 b = new Buf3();
            int r = 0;

            int* p = b.V;
            for (int i = 0; i < 4; i++) p[i] = i + t;
            r += b.V[0] + b.V[3];
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int FixedSizeBufferFixedStmtAfterBarrier(int t, int[] a)
        {
            Buf3 b = new Buf3();
            int r = 0;
            Gpu.SyncThreads();
            int* p = b.V;
            for (int i = 0; i < 4; i++) p[i] = i + t;
            r += b.V[0] + b.V[3];
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferFixedStmtAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = FixedSizeBufferFixedStmtAfterBarrier(t, a);
        }
    }

    public unsafe partial struct Buf4 { public fixed int V[4]; }

    // FixedSizeBufferCopy
    public static unsafe partial class FixedSizeBufferCopyKernels
    {

        [GpuDeviceFunction]
        public static int FixedSizeBufferCopy(int t, int[] a)
        {
            Buf4 b = new Buf4();
            for (int i = 0; i < 4; i++) b.V[i] = i * t + 1;

            Buf4 c = b;
            c.V[0] = 99;
            int r = b.V[0] * 1000 + c.V[0] + c.V[3] + b.V[3] * 100000;
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferCopyKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Buf4 b = new Buf4();
            for (int i = 0; i < 4; i++) b.V[i] = i * t + 1;

            Buf4 c = b;
            c.V[0] = 99;
            int r = b.V[0] * 1000 + c.V[0] + c.V[3] + b.V[3] * 100000;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int FixedSizeBufferCopyAfterBarrier(int t, int[] a)
        {
            Buf4 b = new Buf4();
            for (int i = 0; i < 4; i++) b.V[i] = i * t + 1;
            Gpu.SyncThreads();
            Buf4 c = b;
            c.V[0] = 99;
            int r = b.V[0] * 1000 + c.V[0] + c.V[3] + b.V[3] * 100000;
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferCopyAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = FixedSizeBufferCopyAfterBarrier(t, a);
        }
    }

    public unsafe partial struct Buf2
    {
        public fixed byte B[4];
        public fixed short S[3];
        public fixed char C[2];
        public fixed double D[2];
        public fixed bool F[2];
        public fixed long L[2];
    }

    // FixedSizeBufferTypes
    public static unsafe partial class FixedSizeBufferTypesKernels
    {

        [GpuDeviceFunction]
        public static double FixedSizeBufferTypes(int t, int[] a)
        {
            Buf2 b = new Buf2();
            b.B[3] = (byte)(200 + t % 50);
            b.S[2] = (short)(-t);
            b.C[1] = (char)('a' + t % 26);
            b.D[1] = t * 0.5;
            b.F[1] = (t & 1) == 0;
            b.L[1] = (long)t << 40;

            double r = b.B[3] + b.S[2] + b.C[1] + b.D[1] + (b.F[1] ? 1000 : 0) + b.L[1] + b.B[0] + b.L[0];
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferTypesKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Buf2 b = new Buf2();
            b.B[3] = (byte)(200 + t % 50);
            b.S[2] = (short)(-t);
            b.C[1] = (char)('a' + t % 26);
            b.D[1] = t * 0.5;
            b.F[1] = (t & 1) == 0;
            b.L[1] = (long)t << 40;

            double r = b.B[3] + b.S[2] + b.C[1] + b.D[1] + (b.F[1] ? 1000 : 0) + b.L[1] + b.B[0] + b.L[0];
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static double FixedSizeBufferTypesAfterBarrier(int t, int[] a)
        {
            Buf2 b = new Buf2();
            b.B[3] = (byte)(200 + t % 50);
            b.S[2] = (short)(-t);
            b.C[1] = (char)('a' + t % 26);
            b.D[1] = t * 0.5;
            b.F[1] = (t & 1) == 0;
            b.L[1] = (long)t << 40;
            Gpu.SyncThreads();
            double r = b.B[3] + b.S[2] + b.C[1] + b.D[1] + (b.F[1] ? 1000 : 0) + b.L[1] + b.B[0] + b.L[0];
            return r;
        }

        [GpuKernel]
        public static void FixedSizeBufferTypesAfterBarrierKernel(double[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = FixedSizeBufferTypesAfterBarrier(t, a);
        }
    }

    // UnsafePointerLocal
    public static unsafe partial class UnsafePointerLocalKernels
    {

        [GpuDeviceFunction]
        public static int UnsafePointerLocal(int t, int[] a)
        {
            int x = t;
            int* p = &x;

            *p += 5;
            int** pp = &p;
            **pp += 1;
            int r = x + *p;
            return r;
        }

        [GpuKernel]
        public static void UnsafePointerLocalKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int x = t;
            int* p = &x;

            *p += 5;
            int** pp = &p;
            **pp += 1;
            int r = x + *p;
            o[t] = r;
        }

        [GpuKernel]
        public static void UnsafePointerLocalCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafePointerLocal(t, a);
        }
    }

    // UnsafePointerArith
    public static unsafe partial class UnsafePointerArithKernels
    {

        [GpuDeviceFunction]
        public static int UnsafePointerArith(int t, int[] a)
        {
            int r = 0;
            fixed (int* p = a)
            {

                r = p[t & 7] + *(p + 3) + (int)(p + 4 - (p + 1));
                int* q = p + 2;
                r += q > p ? 100 : 0;
                r += *q++ + *--q;
            }
            return r;
        }

        [GpuKernel]
        public static void UnsafePointerArithKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;
            fixed (int* p = a)
            {

                r = p[t & 7] + *(p + 3) + (int)(p + 4 - (p + 1));
                int* q = p + 2;
                r += q > p ? 100 : 0;
                r += *q++ + *--q;
            }
            o[t] = r;
        }

        [GpuKernel]
        public static void UnsafePointerArithCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafePointerArith(t, a);
        }
    }

    // UnsafePointerCast
    public static unsafe partial class UnsafePointerCastKernels
    {

        [GpuDeviceFunction]
        public static int UnsafePointerCast(int t, int[] a)
        {
            int x = 0x01020304 + t;
            float f = 1.5f * t;

            byte* b = (byte*)&x;
            int r = b[0] + b[1] * 256 + b[3] * 65536;
            r += *(int*)&f;
            void* v = &x;
            r += *(int*)v;
            return r;
        }

        [GpuKernel]
        public static void UnsafePointerCastKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int x = 0x01020304 + t;
            float f = 1.5f * t;

            byte* b = (byte*)&x;
            int r = b[0] + b[1] * 256 + b[3] * 65536;
            r += *(int*)&f;
            void* v = &x;
            r += *(int*)v;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int UnsafePointerCastAfterBarrier(int t, int[] a)
        {
            int x = 0x01020304 + t;
            float f = 1.5f * t;
            Gpu.SyncThreads();
            byte* b = (byte*)&x;
            int r = b[0] + b[1] * 256 + b[3] * 65536;
            r += *(int*)&f;
            void* v = &x;
            r += *(int*)v;
            return r;
        }

        [GpuKernel]
        public static void UnsafePointerCastAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafePointerCastAfterBarrier(t, a);
        }
    }

    public partial struct Ps { public int X; public int Y; }

    // UnsafePointerStructMember
    public static unsafe partial class UnsafePointerStructMemberKernels
    {

        [GpuDeviceFunction]
        public static int UnsafePointerStructMember(int t, int[] a)
        {
            Ps v = new Ps { X = t, Y = 2 };
            Ps* pv = &v;

            pv->X = 9;
            int r = (*pv).Y + pv->X * 10;
            return r;
        }

        [GpuKernel]
        public static void UnsafePointerStructMemberKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Ps v = new Ps { X = t, Y = 2 };
            Ps* pv = &v;

            pv->X = 9;
            int r = (*pv).Y + pv->X * 10;
            o[t] = r;
        }

        [GpuKernel]
        public static void UnsafePointerStructMemberCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafePointerStructMember(t, a);
        }
    }

    // UnsafeSizeofBuiltin
    public static unsafe partial class UnsafeSizeofBuiltinKernels
    {

        [GpuDeviceFunction]
        public static int UnsafeSizeofBuiltin(int t, int[] a)
        {

            int r = sizeof(int) * 100 + sizeof(long) + t;
            return r;
        }

        [GpuKernel]
        public static void UnsafeSizeofBuiltinKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = sizeof(int) * 100 + sizeof(long) + t;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int UnsafeSizeofBuiltinAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = sizeof(int) * 100 + sizeof(long) + t;
            return r;
        }

        [GpuKernel]
        public static void UnsafeSizeofBuiltinAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafeSizeofBuiltinAfterBarrier(t, a);
        }
    }

    // UnsafeStackalloc
    public static unsafe partial class UnsafeStackallocKernels
    {

        [GpuDeviceFunction]
        public static int UnsafeStackalloc(int t, int[] a)
        {
            int* buf = stackalloc int[8];
            for (int i = 0; i < 8; i++) buf[i] = i * t;

            int r = buf[7] + buf[t & 7];
            return r;
        }

        [GpuKernel]
        public static void UnsafeStackallocKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int* buf = stackalloc int[8];
            for (int i = 0; i < 8; i++) buf[i] = i * t;

            int r = buf[7] + buf[t & 7];
            o[t] = r;
        }

        [GpuKernel]
        public static void UnsafeStackallocCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafeStackalloc(t, a);
        }
    }

    // UnsafeBlock
    public static partial class UnsafeBlockKernels
    {

        [GpuDeviceFunction]
        public static int UnsafeBlock(int t, int[] a)
        {
            int r = 0;

            unsafe
            {
                int x = t;
                int* p = &x;
                r = *p + 1;
            }
            return r;
        }

        [GpuKernel]
        public static void UnsafeBlockKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int r = 0;

            unsafe
            {
                int x = t;
                int* p = &x;
                r = *p + 1;
            }
            o[t] = r;
        }

        [GpuKernel]
        public static void UnsafeBlockCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = UnsafeBlock(t, a);
        }
    }
}
