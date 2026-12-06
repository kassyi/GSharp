#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    public partial struct P1
    {
        private int _v;
        public int V { get { return _v; } set { _v = value; } }
        public int Twice { get { return _v * 2; } }
    }

    // PropertyManual
    public static partial class PropertyManualKernels
    {

        [GpuDeviceFunction]
        public static int PropertyManual(int t, int[] a)
        {
            P1 s = new P1();
            s.V = t;

            s.V += 2;
            s.V++;
            int r = s.V + s.Twice;
            return r;
        }

        [GpuKernel]
        public static void PropertyManualKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            P1 s = new P1();
            s.V = t;

            s.V += 2;
            s.V++;
            int r = s.V + s.Twice;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PropertyManualAfterBarrier(int t, int[] a)
        {
            P1 s = new P1();
            s.V = t;
            Gpu.SyncThreads();
            s.V += 2;
            s.V++;
            int r = s.V + s.Twice;
            return r;
        }

        [GpuKernel]
        public static void PropertyManualAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PropertyManualAfterBarrier(t, a);
        }
    }

    public partial struct P2
    {
        private int _p;
        private int _q;
        public int P { get { return _p; } private set { _p = value; } }
        public int Q { get { return _q; } internal set { _q = value; } }
        [GpuDeviceFunction] public void Init(int v) { P = v; Q = v * 2; }
    }

    // PropertyAccessorMods
    public static partial class PropertyAccessorModsKernels
    {

        [GpuDeviceFunction]
        public static int PropertyAccessorMods(int t, int[] a)
        {
            P2 s = new P2();
            s.Init(t);

            s.Q += 1;
            int r = s.P + s.Q;
            return r;
        }

        [GpuKernel]
        public static void PropertyAccessorModsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            P2 s = new P2();
            s.Init(t);

            s.Q += 1;
            int r = s.P + s.Q;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int PropertyAccessorModsAfterBarrier(int t, int[] a)
        {
            P2 s = new P2();
            s.Init(t);
            Gpu.SyncThreads();
            s.Q += 1;
            int r = s.P + s.Q;
            return r;
        }

        [GpuKernel]
        public static void PropertyAccessorModsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = PropertyAccessorModsAfterBarrier(t, a);
        }
    }

    public enum Ea : byte { Zero, One, Two, Three }

    // EnumArithmetic
    public static partial class EnumArithmeticKernels
    {

        [GpuDeviceFunction]
        public static int EnumArithmetic(int t, int[] a)
        {
            Ea e = (Ea)(t & 3);

            Ea n = e + 1;
            int d = Ea.Three - e;
            int r = (int)n + d * 10;
            for (Ea k = Ea.Zero; k <= Ea.Two; k++) r += (int)k * 100;
            r += e > Ea.One ? 1000 : 0;
            return r;
        }

        [GpuKernel]
        public static void EnumArithmeticKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Ea e = (Ea)(t & 3);

            Ea n = e + 1;
            int d = Ea.Three - e;
            int r = (int)n + d * 10;
            for (Ea k = Ea.Zero; k <= Ea.Two; k++) r += (int)k * 100;
            r += e > Ea.One ? 1000 : 0;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int EnumArithmeticAfterBarrier(int t, int[] a)
        {
            Ea e = (Ea)(t & 3);
            Gpu.SyncThreads();
            Ea n = e + 1;
            int d = Ea.Three - e;
            int r = (int)n + d * 10;
            for (Ea k = Ea.Zero; k <= Ea.Two; k++) r += (int)k * 100;
            r += e > Ea.One ? 1000 : 0;
            return r;
        }

        [GpuKernel]
        public static void EnumArithmeticAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = EnumArithmeticAfterBarrier(t, a);
        }
    }

    public enum Eb : byte { A = 1, B = 200 }
    public enum Esb : sbyte { A = -1, B = 100 }
    public enum Es : short { A = -300, B = 30000 }
    public enum Eus : ushort { A = 1, B = 65535 }
    public enum Ei : int { A = int.MinValue, B = int.MaxValue }
    public enum Eu : uint { A = 1, B = uint.MaxValue }
    public enum El : long { A = long.MinValue, B = long.MaxValue }
    public enum Eul : ulong { A = 1, B = ulong.MaxValue }

    // EnumUnderlyingTypes
    public static partial class EnumUnderlyingTypesKernels
    {

        [GpuDeviceFunction]
        public static long EnumUnderlyingTypes(int t, int[] a)
        {
            Eb b = (t & 1) == 0 ? Eb.A : Eb.B;
            Esb sb = (t & 1) == 0 ? Esb.A : Esb.B;
            Es s = (t & 1) == 0 ? Es.A : Es.B;
            Eus us = (t & 1) == 0 ? Eus.A : Eus.B;
            Ei i = (t & 1) == 0 ? Ei.A : Ei.B;
            Eu u = (t & 1) == 0 ? Eu.A : Eu.B;
            El l = (t & 1) == 0 ? El.A : El.B;
            Eul ul = (t & 1) == 0 ? Eul.A : Eul.B;

            long r = (int)b + (int)sb + (int)s + (int)us + (long)i + (long)u + (long)l + (long)ul;
            r += (b == Eb.B ? 1 : 0) + (i > Ei.A ? 10 : 0) + (ul >= Eul.B ? 100 : 0);
            b++;
            r += (int)b;
            r += (long)(Eul)((int)Eul.A + t);
            r += (int)default(Es) + (int)(Esb)(-1 - t);
            return r;
        }

        [GpuKernel]
        public static void EnumUnderlyingTypesKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Eb b = (t & 1) == 0 ? Eb.A : Eb.B;
            Esb sb = (t & 1) == 0 ? Esb.A : Esb.B;
            Es s = (t & 1) == 0 ? Es.A : Es.B;
            Eus us = (t & 1) == 0 ? Eus.A : Eus.B;
            Ei i = (t & 1) == 0 ? Ei.A : Ei.B;
            Eu u = (t & 1) == 0 ? Eu.A : Eu.B;
            El l = (t & 1) == 0 ? El.A : El.B;
            Eul ul = (t & 1) == 0 ? Eul.A : Eul.B;

            long r = (int)b + (int)sb + (int)s + (int)us + (long)i + (long)u + (long)l + (long)ul;
            r += (b == Eb.B ? 1 : 0) + (i > Ei.A ? 10 : 0) + (ul >= Eul.B ? 100 : 0);
            b++;
            r += (int)b;
            r += (long)(Eul)((int)Eul.A + t);
            r += (int)default(Es) + (int)(Esb)(-1 - t);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static long EnumUnderlyingTypesAfterBarrier(int t, int[] a)
        {
            Eb b = (t & 1) == 0 ? Eb.A : Eb.B;
            Esb sb = (t & 1) == 0 ? Esb.A : Esb.B;
            Es s = (t & 1) == 0 ? Es.A : Es.B;
            Eus us = (t & 1) == 0 ? Eus.A : Eus.B;
            Ei i = (t & 1) == 0 ? Ei.A : Ei.B;
            Eu u = (t & 1) == 0 ? Eu.A : Eu.B;
            El l = (t & 1) == 0 ? El.A : El.B;
            Eul ul = (t & 1) == 0 ? Eul.A : Eul.B;
            Gpu.SyncThreads();
            long r = (int)b + (int)sb + (int)s + (int)us + (long)i + (long)u + (long)l + (long)ul;
            r += (b == Eb.B ? 1 : 0) + (i > Ei.A ? 10 : 0) + (ul >= Eul.B ? 100 : 0);
            b++;
            r += (int)b;
            r += (long)(Eul)((int)Eul.A + t);
            r += (int)default(Es) + (int)(Esb)(-1 - t);
            return r;
        }

        [GpuKernel]
        public static void EnumUnderlyingTypesAfterBarrierKernel(long[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = EnumUnderlyingTypesAfterBarrier(t, a);
        }
    }

    [Flags] public enum Fl { None = 0, A = 1, B = 2, C = 4, All = 7 }

    // EnumFlags
    public static partial class EnumFlagsKernels
    {

        [GpuDeviceFunction]
        public static int EnumFlags(int t, int[] a)
        {
            Fl f = (Fl)(t & 7);

            f |= Fl.C;
            f &= ~Fl.A;
            f ^= Fl.B;
            int r = (int)f + ((f & Fl.B) != 0 ? 100 : 0) + ((f | Fl.A) == Fl.All ? 1000 : 0) + (int)(~f & Fl.All) + (((Fl)(t & 7) & Fl.A) != 0 && (f & Fl.A) == 0 ? 10000 : 0);
            return r;
        }

        [GpuKernel]
        public static void EnumFlagsKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Fl f = (Fl)(t & 7);

            f |= Fl.C;
            f &= ~Fl.A;
            f ^= Fl.B;
            int r = (int)f + ((f & Fl.B) != 0 ? 100 : 0) + ((f | Fl.A) == Fl.All ? 1000 : 0) + (int)(~f & Fl.All) + (((Fl)(t & 7) & Fl.A) != 0 && (f & Fl.A) == 0 ? 10000 : 0);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int EnumFlagsAfterBarrier(int t, int[] a)
        {
            Fl f = (Fl)(t & 7);
            Gpu.SyncThreads();
            f |= Fl.C;
            f &= ~Fl.A;
            f ^= Fl.B;
            int r = (int)f + ((f & Fl.B) != 0 ? 100 : 0) + ((f | Fl.A) == Fl.All ? 1000 : 0) + (int)(~f & Fl.All) + (((Fl)(t & 7) & Fl.A) != 0 && (f & Fl.A) == 0 ? 10000 : 0);
            return r;
        }

        [GpuKernel]
        public static void EnumFlagsAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = EnumFlagsAfterBarrier(t, a);
        }
    }

    public static partial class Util
    {
        public const int K = 7;
        [GpuDeviceFunction] public static int Twice(int x) { return x * 2 + K; }
        public static partial class Inner { [GpuDeviceFunction] public static int Thrice(int x) { return x * 3; } }
    }

    // StaticClassHelper
    public static partial class StaticClassHelperKernels
    {

        [GpuDeviceFunction]
        public static int StaticClassHelper(int t, int[] a)
        {

            int r = Util.Twice(t) + Util.Inner.Thrice(t) + Util.K;
            return r;
        }

        [GpuKernel]
        public static void StaticClassHelperKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = Util.Twice(t) + Util.Inner.Thrice(t) + Util.K;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int StaticClassHelperAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            int r = Util.Twice(t) + Util.Inner.Thrice(t) + Util.K;
            return r;
        }

        [GpuKernel]
        public static void StaticClassHelperAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = StaticClassHelperAfterBarrier(t, a);
        }
    }

    public partial struct BoxC<T> { public T V; public BoxC(T v) { V = v; } }

    // GenericStructCtor
    public static partial class GenericStructCtorKernels
    {

        [GpuDeviceFunction]
        public static int GenericStructCtor(int t, int[] a)
        {
            BoxC<int> b = new BoxC<int>(t);

            int r = b.V;
            return r;
        }

        [GpuKernel]
        public static void GenericStructCtorKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            BoxC<int> b = new BoxC<int>(t);

            int r = b.V;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int GenericStructCtorAfterBarrier(int t, int[] a)
        {
            BoxC<int> b = new BoxC<int>(t);
            Gpu.SyncThreads();
            int r = b.V;
            return r;
        }

        [GpuKernel]
        public static void GenericStructCtorAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = GenericStructCtorAfterBarrier(t, a);
        }
    }

    public partial struct BoxF<T> { public T V; public int Tag; }

    // GenericStructFieldsOnly
    public static partial class GenericStructFieldsOnlyKernels
    {

        [GpuDeviceFunction]
        public static int GenericStructFieldsOnly(int t, int[] a)
        {
            BoxF<int> b = new BoxF<int> { V = t, Tag = 1 };
            BoxF<float> f = new BoxF<float> { V = t * 0.5f };

            int r = b.V + b.Tag + (int)f.V;
            return r;
        }

        [GpuKernel]
        public static void GenericStructFieldsOnlyKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            BoxF<int> b = new BoxF<int> { V = t, Tag = 1 };
            BoxF<float> f = new BoxF<float> { V = t * 0.5f };

            int r = b.V + b.Tag + (int)f.V;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int GenericStructFieldsOnlyAfterBarrier(int t, int[] a)
        {
            BoxF<int> b = new BoxF<int> { V = t, Tag = 1 };
            BoxF<float> f = new BoxF<float> { V = t * 0.5f };
            Gpu.SyncThreads();
            int r = b.V + b.Tag + (int)f.V;
            return r;
        }

        [GpuKernel]
        public static void GenericStructFieldsOnlyAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = GenericStructFieldsOnlyAfterBarrier(t, a);
        }
    }

    public partial struct Pair<A, B> { public A First; public B Second; public Pair(A a, B b) { First = a; Second = b; } }
    public partial struct Wrap<T> { public T Inner; }

    // GenericStructNested
    public static partial class GenericStructNestedKernels
    {

        [GpuDeviceFunction]
        public static int GenericStructNested(int t, int[] a)
        {
            Pair<int, double> p = new Pair<int, double>(t, 2.5);
            Wrap<Pair<int, double>> w = new Wrap<Pair<int, double>>();
            w.Inner = p;
            Wrap<Wrap<int>> ww = new Wrap<Wrap<int>>();
            ww.Inner.Inner = 9;

            int r = w.Inner.First + (int)(w.Inner.Second * 2) + ww.Inner.Inner * 100;
            return r;
        }

        [GpuKernel]
        public static void GenericStructNestedKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            Pair<int, double> p = new Pair<int, double>(t, 2.5);
            Wrap<Pair<int, double>> w = new Wrap<Pair<int, double>>();
            w.Inner = p;
            Wrap<Wrap<int>> ww = new Wrap<Wrap<int>>();
            ww.Inner.Inner = 9;

            int r = w.Inner.First + (int)(w.Inner.Second * 2) + ww.Inner.Inner * 100;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int GenericStructNestedAfterBarrier(int t, int[] a)
        {
            Pair<int, double> p = new Pair<int, double>(t, 2.5);
            Wrap<Pair<int, double>> w = new Wrap<Pair<int, double>>();
            w.Inner = p;
            Wrap<Wrap<int>> ww = new Wrap<Wrap<int>>();
            ww.Inner.Inner = 9;
            Gpu.SyncThreads();
            int r = w.Inner.First + (int)(w.Inner.Second * 2) + ww.Inner.Inner * 100;
            return r;
        }

        [GpuKernel]
        public static void GenericStructNestedAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = GenericStructNestedAfterBarrier(t, a);
        }
    }

    public partial struct Gs<T> { public static int Count; public T V; }

    // GenericStructStaticField
    public static partial class GenericStructStaticFieldKernels
    {

        [GpuDeviceFunction]
        public static int GenericStructStaticField(int t, int[] a)
        {

            int r = t;
            Gs<int> g = new Gs<int>();
            r += g.V;
            return r;
        }

        [GpuKernel]
        public static void GenericStructStaticFieldKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

            int r = t;
            Gs<int> g = new Gs<int>();
            r += g.V;
            o[t] = r;
        }
    }
}
