#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.LanguageFeatures.CSharp1And2
{
    namespace OuterNs.InnerNs
    {
        public partial struct DottedNamespaceValue
        {
            public int X;
        }
    }

    namespace OuterNs
    {
        namespace InnerNs2
        {
            public partial struct NestedNamespaceValue
            {
                public int X;
            }
        }
    }

    public static partial class NestedNamespaceKernels
    {
        [GpuDeviceFunction]
        public static int NestedNamespace(int t)
        {
            OuterNs.InnerNs.DottedNamespaceValue a1 = new OuterNs.InnerNs.DottedNamespaceValue { X = t };
            OuterNs.InnerNs2.NestedNamespaceValue a2 = new OuterNs.InnerNs2.NestedNamespaceValue { X = 5 };
            return a1.X + a2.X;
        }

        [GpuKernel]
        public static void NestedNamespaceKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NestedNamespace(t);
        }

        [GpuDeviceFunction]
        public static int NestedNamespaceAfterBarrier(int t)
        {
            OuterNs.InnerNs.DottedNamespaceValue a1 = new OuterNs.InnerNs.DottedNamespaceValue { X = t };
            OuterNs.InnerNs2.NestedNamespaceValue a2 = new OuterNs.InnerNs2.NestedNamespaceValue { X = 5 };
            Gpu.SyncThreads();
            return a1.X + a2.X;
        }

        [GpuKernel]
        public static void NestedNamespaceAfterBarrierKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = NestedNamespaceAfterBarrier(t);
        }
    }
}
