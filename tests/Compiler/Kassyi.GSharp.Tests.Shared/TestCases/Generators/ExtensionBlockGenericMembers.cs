using Kassyi.GSharp.Core;

namespace ExtensionBlockGenericCase;

public struct Box<T> where T : unmanaged
{
    public T Value;
}

public static partial class Ext
{
    extension<T>(Box<T> box) where T : unmanaged
    {
        // Names the type parameter of the block: GSH0003, as for a member of a generic type
        [GpuDeviceFunction]
        public static int Size(T x) => 4;

        // Does not name it: the same function for every type argument
        [GpuDeviceFunction]
        public static int Four() => 4;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data)
    {
        data[0] = Box<int>.Size(data[1]) + Box<int>.Four();
    }
}
