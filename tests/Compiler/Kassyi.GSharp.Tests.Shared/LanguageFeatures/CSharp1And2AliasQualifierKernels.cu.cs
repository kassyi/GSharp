#nullable enable
using Kassyi.GSharp.Core;
using ZNsAlias = Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    // AliasQualifierVec2: the type that the alias qualifier names
    public partial struct ZNsVec2 { public int X; }

    // AliasQualifierBox: a generic type that the alias qualifier names
    public partial struct ZNsBox<T> where T : unmanaged { public T V; }

    // AliasQualifier: Alias::Type, which the generated file must resolve without the using alias of the user's file. The
    // functions with a barrier repeat the statements of the one without; keep them identical, the tests compare them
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

        [GpuKernel]
        public static void AliasQualifierCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifier(t, a);
        }

        // The alias-qualified names stand after the barrier, in a statement that the state machine resumes
        [GpuDeviceFunction]
        public static int AliasQualifierNamesAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            ZNsAlias::ZNsVec2 u = new ZNsAlias::ZNsVec2 { X = 3 };
            return u.X + t;
        }

        [GpuKernel]
        public static void AliasQualifierNamesAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifierNamesAfterBarrier(t, a);
        }

        // The host reference of the loop below: the same statements without the barrier, which the host cannot run
        // (a plain method, which no kernel calls); keep the two identical, the tests compare them
        public static int AliasQualifierInLoop(int t, int[] a)
        {
            int sum = 0;
            for (int i = 0; i < 3; i++)
            {
                ZNsAlias::ZNsVec2 u = new ZNsAlias::ZNsVec2 { X = i };
                sum += u.X + t;
            }
            return sum;
        }

        // The alias-qualified names stand in a loop that holds a barrier
        [GpuDeviceFunction]
        public static int AliasQualifierInBarrierLoop(int t, int[] a)
        {
            int sum = 0;
            for (int i = 0; i < 3; i++)
            {
                Gpu.SyncThreads();
                ZNsAlias::ZNsVec2 u = new ZNsAlias::ZNsVec2 { X = i };
                sum += u.X + t;
            }
            return sum;
        }

        [GpuKernel]
        public static void AliasQualifierInBarrierLoopKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifierInBarrierLoop(t, a);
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

        [GpuKernel]
        public static void AliasQualifierGenericCallKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifierGeneric(t, a);
        }

        [GpuKernel]
        public static void AliasQualifierGenericKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            ZNsAlias::ZNsBox<int> w = new ZNsAlias::ZNsBox<int> { V = 4 };
            o[t] = w.V + t;
        }

        [GpuDeviceFunction]
        public static int AliasQualifierGenericNamesAfterBarrier(int t, int[] a)
        {
            Gpu.SyncThreads();
            ZNsAlias::ZNsBox<int> w = new ZNsAlias::ZNsBox<int> { V = 4 };
            return w.V + t;
        }

        [GpuKernel]
        public static void AliasQualifierGenericNamesAfterBarrierKernel(int[] o, int[] a)
        {
            int t = ThreadIndex.X;
            o[t] = AliasQualifierGenericNamesAfterBarrier(t, a);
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
