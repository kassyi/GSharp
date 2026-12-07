#nullable enable
using Kassyi.GSharp.Core;
using VAlias = Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec;
using MathAlias = System.Math;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // EscapedIdentifiers
    public static partial class EscapedIdentifiersKernels
    {

        [GpuDeviceFunction]
        public static int EscapedIdentifiers(int t, int[] a)
        {
            int x1 = t;
            int y2 = 2;
            int \u0061bc = 3;

            int r = x1 + y2 * 10 + abc * 100;
            return r;
        }

        [GpuKernel]
        public static void EscapedIdentifiersKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int x1 = t;
            int y2 = 2;
            int \u0061bc = 3;

            int r = x1 + y2 * 10 + abc * 100;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int EscapedIdentifiersAfterBarrier(int t, int[] a)
        {
            int x1 = t;
            int y2 = 2;
            int \u0061bc = 3;
            Gpu.SyncThreads();
            int r = x1 + y2 * 10 + abc * 100;
            return r;
        }

        [GpuKernel]
        public static void EscapedIdentifiersAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = EscapedIdentifiersAfterBarrier(t, a);
        }
    }

    public partial struct Verb { public int @ref; public int @in; [GpuDeviceFunction] public int @event(int @params) { return @params + @ref; } }

    // VerbatimIdentifiers
    public static partial class VerbatimIdentifiersKernels
    {

        [GpuDeviceFunction]
        public static int @new(int @object) { return @object * 2; }

        [GpuDeviceFunction]
        public static int VerbatimIdentifiers(int t, int[] a)
        {
            int @class = t;
            int @int = 2;
            Verb v = new Verb { @ref = 4, @in = 5 };

            int r = @class + @int + v.@event(3) + v.@in + @new(t);
            return r;
        }

        [GpuKernel]
        public static void VerbatimIdentifiersKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int @class = t;
            int @int = 2;
            Verb v = new Verb { @ref = 4, @in = 5 };

            int r = @class + @int + v.@event(3) + v.@in + @new(t);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int VerbatimIdentifiersAfterBarrier(int t, int[] a)
        {
            int @class = t;
            int @int = 2;
            Verb v = new Verb { @ref = 4, @in = 5 };
            Gpu.SyncThreads();
            int r = @class + @int + v.@event(3) + v.@in + @new(t);
            return r;
        }

        [GpuKernel]
        public static void VerbatimIdentifiersAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = VerbatimIdentifiersAfterBarrier(t, a);
        }
    }

    // CppKeywordIdentifiers
    public static partial class CppKeywordIdentifiersKernels
    {

        [GpuDeviceFunction]
        public static int Use(int auto, int register, int signed) { return auto + register * 2 + signed * 3; }
        [GpuDeviceFunction]
        public static int min(int a1, int b1) { return a1 < b1 ? a1 : b1; }
        [GpuDeviceFunction]
        public static int abs(int v) { return v < 0 ? -v : v; }

        [GpuDeviceFunction]
        public static int CppKeywordIdentifiers(int t, int[] a)
        {
            int auto = t;
            int register = 2;
            int signed = 3;
            int template = 4;
            int typename = 5;
            int delete = 6;
            int friend = 7;
            int typedef = 8;
            int and = 9;
            int or = 10;
            int not = 11;
            int xor = 12;
            int inline = 13;
            int mutable = 14;
            int asm = 15;
            int NULL = 16;
            int max = 17;
            int printf = 18;
            int threadIdx = 19;
            int INT_MAX = 20;
            int near = 21;
            int far = 22;
            int small = 23;
            int interface_ = 24;

            int r = auto + register + signed + template + typename + delete + friend + typedef + and + or + not + xor + inline + mutable + asm + NULL + max + printf + threadIdx + INT_MAX + near + far + small + interface_;
            r += Use(1, 2, 3) + min(r, 5) + abs(-r);
            return r;
        }

        [GpuKernel]
        public static void CppKeywordIdentifiersKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            int auto = t;
            int register = 2;
            int signed = 3;
            int template = 4;
            int typename = 5;
            int delete = 6;
            int friend = 7;
            int typedef = 8;
            int and = 9;
            int or = 10;
            int not = 11;
            int xor = 12;
            int inline = 13;
            int mutable = 14;
            int asm = 15;
            int NULL = 16;
            int max = 17;
            int printf = 18;
            int threadIdx = 19;
            int INT_MAX = 20;
            int near = 21;
            int far = 22;
            int small = 23;
            int interface_ = 24;

            int r = auto + register + signed + template + typename + delete + friend + typedef + and + or + not + xor + inline + mutable + asm + NULL + max + printf + threadIdx + INT_MAX + near + far + small + interface_;
            r += Use(1, 2, 3) + min(r, 5) + abs(-r);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int CppKeywordIdentifiersAfterBarrier(int t, int[] a)
        {
            int auto = t;
            int register = 2;
            int signed = 3;
            int template = 4;
            int typename = 5;
            int delete = 6;
            int friend = 7;
            int typedef = 8;
            int and = 9;
            int or = 10;
            int not = 11;
            int xor = 12;
            int inline = 13;
            int mutable = 14;
            int asm = 15;
            int NULL = 16;
            int max = 17;
            int printf = 18;
            int threadIdx = 19;
            int INT_MAX = 20;
            int near = 21;
            int far = 22;
            int small = 23;
            int interface_ = 24;
            Gpu.SyncThreads();
            int r = auto + register + signed + template + typename + delete + friend + typedef + and + or + not + xor + inline + mutable + asm + NULL + max + printf + threadIdx + INT_MAX + near + far + small + interface_;
            r += Use(1, 2, 3) + min(r, 5) + abs(-r);
            return r;
        }

        [GpuKernel]
        public static void CppKeywordIdentifiersAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CppKeywordIdentifiersAfterBarrier(t, a);
        }
    }

    public partial struct float2 { public float x; public float y; }
    public partial struct dim3 { public int x; }
    public partial struct int4 { public int x; public int y; public int z; public int w; }

    // CppNamesInTypes
    public static partial class CppNamesInTypesKernels
    {

        [GpuDeviceFunction]
        public static float2 make_float2(float x, float y) { float2 v; v.x = x; v.y = y; return v; }

        [GpuDeviceFunction]
        public static int CppNamesInTypes(int t, int[] a)
        {
            float2 f = make_float2(t, 0.5f);
            dim3 d = new dim3 { x = t };
            int4 i = new int4 { x = t, w = 1 };

            int r = (int)f.x + (int)(f.y * 2) + d.x + i.x + i.w;
            return r;
        }

        [GpuKernel]
        public static void CppNamesInTypesKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            float2 f = make_float2(t, 0.5f);
            dim3 d = new dim3 { x = t };
            int4 i = new int4 { x = t, w = 1 };

            int r = (int)f.x + (int)(f.y * 2) + d.x + i.x + i.w;
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int CppNamesInTypesAfterBarrier(int t, int[] a)
        {
            float2 f = make_float2(t, 0.5f);
            dim3 d = new dim3 { x = t };
            int4 i = new int4 { x = t, w = 1 };
            Gpu.SyncThreads();
            int r = (int)f.x + (int)(f.y * 2) + d.x + i.x + i.w;
            return r;
        }

        [GpuKernel]
        public static void CppNamesInTypesAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = CppNamesInTypesAfterBarrier(t, a);
        }
    }

    public partial struct NsVec { public int X; }

    // NamespaceAliasUsing
    public static partial class NamespaceAliasUsingKernels
    {

        [GpuDeviceFunction]
        public static int NamespaceAliasUsing(int t, int[] a)
        {
            VAlias v = new VAlias { X = t };

            int r = v.X + MathAlias.Abs(t - 16);
            return r;
        }

        [GpuKernel]
        public static void NamespaceAliasUsingKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            VAlias v = new VAlias { X = t };

            int r = v.X + MathAlias.Abs(t - 16);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NamespaceAliasUsingAfterBarrier(int t, int[] a)
        {
            VAlias v = new VAlias { X = t };
            Gpu.SyncThreads();
            int r = v.X + MathAlias.Abs(t - 16);
            return r;
        }

        [GpuKernel]
        public static void NamespaceAliasUsingAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NamespaceAliasUsingAfterBarrier(t, a);
        }
    }

    public partial struct NsVec3 { public int X; }

    // NamespaceGlobalQualifier
    public static partial class NamespaceGlobalQualifierKernels
    {

        [GpuDeviceFunction]
        public static int NamespaceGlobalQualifier(int t, int[] a)
        {
            global::Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec3 w = new global::Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec3 { X = 2 };

            int r = w.X * 10 + global::System.Math.Max(t, 3) + System.Math.Min(t, 9);
            return r;
        }

        [GpuKernel]
        public static void NamespaceGlobalQualifierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            global::Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec3 w = new global::Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec3 { X = 2 };

            int r = w.X * 10 + global::System.Math.Max(t, 3) + System.Math.Min(t, 9);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int NamespaceGlobalQualifierAfterBarrier(int t, int[] a)
        {
            global::Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec3 w = new global::Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2.NsVec3 { X = 2 };
            Gpu.SyncThreads();
            int r = w.X * 10 + global::System.Math.Max(t, 3) + System.Math.Min(t, 9);
            return r;
        }

        [GpuKernel]
        public static void NamespaceGlobalQualifierAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = NamespaceGlobalQualifierAfterBarrier(t, a);
        }
    }

    [AttributeUsage(AttributeTargets.All)]
    public sealed partial class MarkAttribute : Attribute { public MarkAttribute(int k) { K = k; } public int K { get; set; } public int N; }
    [Mark(3, N = 2)]
    public partial struct AttrStruct { [Mark(1)] public int X; }

    // AttributesOnDeviceCode
    public static partial class AttributesOnDeviceCodeKernels
    {

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        [GpuDeviceFunction]
        public static int NoInl(int x) { return x + 1; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        [GpuDeviceFunction]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I4)]
        [Mark(7)]
        public static int Inl(int x) { return x * 2; }

        [GpuDeviceFunction]
        public static int AttributesOnDeviceCode(int t, int[] a)
        {
            AttrStruct s = new AttrStruct { X = t };

            int r = NoInl(s.X) + Inl(t);
            return r;
        }

        [GpuKernel]
        public static void AttributesOnDeviceCodeKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            AttrStruct s = new AttrStruct { X = t };

            int r = NoInl(s.X) + Inl(t);
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int AttributesOnDeviceCodeAfterBarrier(int t, int[] a)
        {
            AttrStruct s = new AttrStruct { X = t };
            Gpu.SyncThreads();
            int r = NoInl(s.X) + Inl(t);
            return r;
        }

        [GpuKernel]
        public static void AttributesOnDeviceCodeAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AttributesOnDeviceCodeAfterBarrier(t, a);
        }
    }

    // ObsoleteCall
    public static partial class ObsoleteCallKernels
    {

        [Obsolete("use another function")]
        [GpuDeviceFunction]
        public static int Old(int x) { return x + 1; }

        [GpuDeviceFunction]
        public static int ObsoleteCall(int t, int[] a)
        {

    #pragma warning disable CS0618
            int r = Old(t);
    #pragma warning restore CS0618
            return r;
        }

        [GpuKernel]
        public static void ObsoleteCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;

    #pragma warning disable CS0618
            int r = Old(t);
    #pragma warning restore CS0618
            o[t] = r;
        }

        [GpuDeviceFunction]
        public static int ObsoleteCallAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
    #pragma warning disable CS0618
            int r = Old(t);
    #pragma warning restore CS0618
            return r;
        }

        [GpuKernel]
        public static void ObsoleteCallAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = ObsoleteCallAfterBarrier(t, a);
        }
    }
}
