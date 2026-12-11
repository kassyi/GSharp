using Kassyi.GSharp.Core;

namespace AotNameTest
{
    public struct S<T> where T : unmanaged
    {
        public class C
        {
            public struct Leaf { public T Value; }
        }
    }

    // Leaf is in a class, not in the struct, so its shadow is not nested in the shadow of S<int> or S<long>: the
    // type argument of S has to be in the name of the shadow.
    public static partial class K
    {
        [GpuKernel]
        public static void Run(long[] data, S<int>.C.Leaf first, S<long>.C.Leaf second)
        {
            data[ThreadIndex.X] = first.Value + second.Value;
        }
    }
}
