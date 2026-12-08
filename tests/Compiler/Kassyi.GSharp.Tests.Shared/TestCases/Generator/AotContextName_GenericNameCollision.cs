using Kassyi.GSharp.Core;

namespace AotNameTest
{
    public struct Box<T> where T : unmanaged { public T Value; }
    public struct Box_Int32 { public int Value; }

    // Box<int> is AotContexts.Box_Int32, the name that this struct has by itself.
    public static partial class K
    {
        [GpuKernel]
        public static void Run(long[] data, Box<int> first, Box_Int32 second)
        {
            data[ThreadIndex.X] = first.Value + second.Value;
        }
    }
}
