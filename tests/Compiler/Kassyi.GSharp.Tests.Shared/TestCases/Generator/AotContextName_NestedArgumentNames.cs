using Kassyi.GSharp.Core;

namespace AotNameTest
{
    public struct Holder<T> where T : unmanaged { public struct Inner { public int V; } }
    public struct Inner { public int V; }
    public struct Q { public int X; }
    public struct Pair<A, B> where A : unmanaged where B : unmanaged { public A F; public B S; }
    public struct Pair<A, B, C> where A : unmanaged where B : unmanaged where C : unmanaged
    {
        public A F;
        public B S;
        public C T;
    }

    // Both are AotContexts.Pair_Holder1_Int32_Inner_Q: the nesting separator is not in the name of a type argument.
    public static partial class K
    {
        [GpuKernel]
        public static void Run(int[] data, Pair<Holder<int>.Inner, Q> first, Pair<Holder<int>, Inner, Q> second)
        {
            data[ThreadIndex.X] = first.F.V + second.S.V;
        }
    }
}
