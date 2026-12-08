#nullable enable
using Kassyi.GSharp.Core;
using ZNsAlias = Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // AliasQualifierVec2: the type that the alias qualifier names
    public partial struct ZNsVec2 { public int X; }

    // AliasQualifierBox: a generic type that the alias qualifier names
    public partial struct ZNsBox<T> where T : unmanaged { public T V; }

    // AliasQualifier: Alias::Type, which the generated file must resolve without the using alias of the user's file
    public static partial class AliasQualifierKernels
    {
        [GpuDeviceFunction]
        public static int AliasQualifier(int t, int[] a)
        {
            ZNsAlias::ZNsVec2 u = new ZNsAlias::ZNsVec2 { X = 3 };
            return u.X + t;
        }

        [GpuKernel]
        public static void AliasQualifierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            ZNsAlias::ZNsVec2 u = new ZNsAlias::ZNsVec2 { X = 3 };
            o[t] = u.X + t;
        }

        [GpuDeviceFunction]
        public static int AliasQualifierAfterBarrier(int t, int[] a)
        {
            ZNsAlias::ZNsVec2 u = new ZNsAlias::ZNsVec2 { X = 3 };
            Gpu.SyncThreads();
            return u.X + t;
        }

        [GpuKernel]
        public static void AliasQualifierAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifierAfterBarrier(t, a);
        }
    }

    // AliasQualifierGeneric: Alias::Type<T>, whose type argument stays
    public static partial class AliasQualifierGenericKernels
    {
        [GpuDeviceFunction]
        public static int AliasQualifierGeneric(int t, int[] a)
        {
            ZNsAlias::ZNsBox<int> w = new ZNsAlias::ZNsBox<int> { V = 4 };
            return w.V + t;
        }

        [GpuDeviceFunction]
        public static int AliasQualifierGenericAfterBarrier(int t, int[] a)
        {
            ZNsAlias::ZNsBox<int> w = new ZNsAlias::ZNsBox<int> { V = 4 };
            Gpu.SyncThreads();
            return w.V + t;
        }

        [GpuKernel]
        public static void AliasQualifierGenericAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifierGenericAfterBarrier(t, a);
        }
    }
}
