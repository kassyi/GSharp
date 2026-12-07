#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    public partial struct V2
    {
        public int X;
        public int Y;
        public V2(int x, int y) { X = x; Y = y; }
        [GpuDeviceFunction] public int Sum() { return X + Y; }
        [GpuDeviceFunction] public void Add(int d) { X += d; Y += d; }
    }

    // StructCopySemantics
    public static partial class StructCopySemanticsKernels
    {

        [GpuDeviceFunction] private static void Mutate(V2 v) { v.X = 5; v.Add(1); }
        [GpuDeviceFunction] private static V2 Change(V2 v) { v.Y = 77; return v; }

        [GpuDeviceFunction]
        public static int StructCopySemantics(int t, int[] a)
        {
            V2 p = new V2(t, 1);
            V2 q = p;

            q.X = 99;
            Mutate(p);
            V2 c = Change(p);
            int r = p.X * 1000 + q.X + c.Y * 100000 + p.Y;
            return r;
        }

        [GpuKernel]
        public static void StructCopySemanticsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            V2 p = new V2(t, 1);
            V2 q = p;

            q.X = 99;
            Mutate(p);
            V2 c = Change(p);
            int r = p.X * 1000 + q.X + c.Y * 100000 + p.Y;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StructCopySemanticsAfterBarrier(int t, int[] a)
        {
            V2 p = new V2(t, 1);
            V2 q = p;
            Gpu.SyncThreads();
            q.X = 99;
            Mutate(p);
            V2 c = Change(p);
            int r = p.X * 1000 + q.X + c.Y * 100000 + p.Y;
            return r;
        }

        [GpuKernel]
        public static void StructCopySemanticsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StructCopySemanticsAfterBarrier(t, a);
        }
    }

    public partial struct In { public int X; public int Y; }
    public partial struct Out { public In Inner; public int Z; }

    // StructNested
    public static partial class StructNestedKernels
    {

        [GpuDeviceFunction]
        public static int StructNested(int t, int[] a)
        {
            Out ow = new Out();
            ow.Inner.X = t;
            ow.Z = 5;

            In c = ow.Inner;
            c.X = 100;
            ow.Inner.Y = c.X + 1;
            int r = ow.Inner.X * 1000 + ow.Inner.Y + ow.Z;
            return r;
        }

        [GpuKernel]
        public static void StructNestedKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Out ow = new Out();
            ow.Inner.X = t;
            ow.Z = 5;

            In c = ow.Inner;
            c.X = 100;
            ow.Inner.Y = c.X + 1;
            int r = ow.Inner.X * 1000 + ow.Inner.Y + ow.Z;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StructNestedAfterBarrier(int t, int[] a)
        {
            Out ow = new Out();
            ow.Inner.X = t;
            ow.Z = 5;
            Gpu.SyncThreads();
            In c = ow.Inner;
            c.X = 100;
            ow.Inner.Y = c.X + 1;
            int r = ow.Inner.X * 1000 + ow.Inner.Y + ow.Z;
            return r;
        }

        [GpuKernel]
        public static void StructNestedAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StructNestedAfterBarrier(t, a);
        }
    }

    public partial struct V3
    {
        public readonly int RX;
        public int Y;
        public V3(int x, int y) { RX = x; Y = y; }
        public V3(int x) : this(x, x * 2) { }
        [GpuDeviceFunction] public void Reset(int v) { this = new V3(v, v + 1); }
    }

    // StructThisAssignCtorChain
    public static partial class StructThisAssignCtorChainKernels
    {

        [GpuDeviceFunction]
        public static int StructThisAssignCtorChain(int t, int[] a)
        {
            V3 v = new V3(t);

            int r = v.RX + v.Y;
            v.Reset(t + 10);
            r += v.RX * 100 + v.Y;
            return r;
        }

        [GpuKernel]
        public static void StructThisAssignCtorChainKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            V3 v = new V3(t);

            int r = v.RX + v.Y;
            v.Reset(t + 10);
            r += v.RX * 100 + v.Y;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StructThisAssignCtorChainAfterBarrier(int t, int[] a)
        {
            V3 v = new V3(t);
            Gpu.SyncThreads();
            int r = v.RX + v.Y;
            v.Reset(t + 10);
            r += v.RX * 100 + v.Y;
            return r;
        }

        [GpuKernel]
        public static void StructThisAssignCtorChainAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StructThisAssignCtorChainAfterBarrier(t, a);
        }
    }

    public partial struct V4 { public int X; [GpuDeviceFunction] public void Add(int d) { X += d; } }
    public partial struct Hold
    {
        public readonly V4 RV;
        public Hold(int x) { RV = new V4 { X = x }; }
        [GpuDeviceFunction] public int AddAndRead() { RV.Add(5); return RV.X; }
    }

    // StructReadonlyFieldCopy
    public static partial class StructReadonlyFieldCopyKernels
    {

        [GpuDeviceFunction]
        public static int StructReadonlyFieldCopy(int t, int[] a)
        {
            Hold h = new Hold(t);

            int r = h.AddAndRead() * 100 + h.RV.X;
            return r;
        }

        [GpuKernel]
        public static void StructReadonlyFieldCopyKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Hold h = new Hold(t);

            int r = h.AddAndRead() * 100 + h.RV.X;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StructReadonlyFieldCopyAfterBarrier(int t, int[] a)
        {
            Hold h = new Hold(t);
            Gpu.SyncThreads();
            int r = h.AddAndRead() * 100 + h.RV.X;
            return r;
        }

        [GpuKernel]
        public static void StructReadonlyFieldCopyAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StructReadonlyFieldCopyAfterBarrier(t, a);
        }
    }

    public partial struct V5b
    {
        public const int Size = 2;
        public int X;
        [GpuDeviceFunction] public static int Dot(V5b a, V5b b) { return a.X * b.X * Size; }
    }

    // StructConstOnly
    public static partial class StructConstOnlyKernels
    {

        [GpuDeviceFunction]
        public static int StructConstOnly(int t, int[] a)
        {
            V5b v = new V5b { X = t };

            int r = V5b.Dot(v, v) + V5b.Size;
            return r;
        }

        [GpuKernel]
        public static void StructConstOnlyKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            V5b v = new V5b { X = t };

            int r = V5b.Dot(v, v) + V5b.Size;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StructConstOnlyAfterBarrier(int t, int[] a)
        {
            V5b v = new V5b { X = t };
            Gpu.SyncThreads();
            int r = V5b.Dot(v, v) + V5b.Size;
            return r;
        }

        [GpuKernel]
        public static void StructConstOnlyAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StructConstOnlyAfterBarrier(t, a);
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]
    public partial struct Vol
    {
        public byte B;
        public volatile int V;
        public short S;
    }

    // VolatileFieldStruct
    public static partial class VolatileFieldStructKernels
    {

        [GpuDeviceFunction]
        public static int VolatileFieldStruct(int t, int[] a)
        {
            Vol v = new Vol();
            v.B = (byte)t;

            v.V = t * 3;
            v.S = (short)(-t);
            int r = v.B + v.V + v.S;
            return r;
        }

        [GpuKernel]
        public static void VolatileFieldStructKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Vol v = new Vol();
            v.B = (byte)t;

            v.V = t * 3;
            v.S = (short)(-t);
            int r = v.B + v.V + v.S;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int VolatileFieldStructAfterBarrier(int t, int[] a)
        {
            Vol v = new Vol();
            v.B = (byte)t;
            Gpu.SyncThreads();
            v.V = t * 3;
            v.S = (short)(-t);
            int r = v.B + v.V + v.S;
            return r;
        }

        [GpuKernel]
        public static void VolatileFieldStructAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = VolatileFieldStructAfterBarrier(t, a);
        }
    }

    public unsafe partial struct Pf { public int* P; public int N; }

    // PointerFieldStruct
    public static unsafe partial class PointerFieldStructKernels
    {

        [GpuDeviceFunction]
        public static int PointerFieldStruct(int t, int[] a)
        {
            int x = t;
            Pf s = new Pf { P = &x, N = 2 };

            *s.P += s.N;
            int r = x + *s.P;
            return r;
        }

        [GpuKernel]
        public static void PointerFieldStructKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int x = t;
            Pf s = new Pf { P = &x, N = 2 };

            *s.P += s.N;
            int r = x + *s.P;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PointerFieldStructAfterBarrier(int t, int[] a)
        {
            int x = t;
            Pf s = new Pf { P = &x, N = 2 };
            Gpu.SyncThreads();
            *s.P += s.N;
            int r = x + *s.P;
            return r;
        }

        [GpuKernel]
        public static void PointerFieldStructAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PointerFieldStructAfterBarrier(t, a);
        }
    }

    public partial struct Nest
    {
        public partial struct Part { public int X; }
        public enum Kind : byte { A = 1, B = 2 }
        public const int K = 4;
        public Part P;
        public Kind D;
    }

    // NestedTypesInStruct
    public static partial class NestedTypesInStructKernels
    {

        [GpuDeviceFunction]
        public static int NestedTypesInStruct(int t, int[] a)
        {
            Nest n = new Nest();
            n.P.X = t;
            n.D = Nest.Kind.B;

            int r = n.P.X + (int)n.D * 100 + Nest.K;
            return r;
        }

        [GpuKernel]
        public static void NestedTypesInStructKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Nest n = new Nest();
            n.P.X = t;
            n.D = Nest.Kind.B;

            int r = n.P.X + (int)n.D * 100 + Nest.K;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NestedTypesInStructAfterBarrier(int t, int[] a)
        {
            Nest n = new Nest();
            n.P.X = t;
            n.D = Nest.Kind.B;
            Gpu.SyncThreads();
            int r = n.P.X + (int)n.D * 100 + Nest.K;
            return r;
        }

        [GpuKernel]
        public static void NestedTypesInStructAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NestedTypesInStructAfterBarrier(t, a);
        }
    }
}
