using Kassyi.GSharp.Core;

namespace ExtensionBlockInternalErrorCase;

// The transpiler throws on a struct whose field initializer creates a SharedMemory<T> (see TranspilerException.cu.cs)
public struct SharedMemoryInGetter
{
    public int A;

    public int Size = new SharedMemory<int>(4)[0];

    public SharedMemoryInGetter(int a)
    {
        A = a;
    }
}

public static partial class Ext
{
    extension(int value)
    {
        [GpuDeviceFunction]
        public static int Read(SharedMemoryInGetter v) => v.Size;
    }
}

public static partial class Kern
{
    [GpuKernel]
    public static void K(int[] data, SharedMemoryInGetter v)
    {
        data[0] = int.Read(v);
    }

    [GpuKernel]
    public static void Other(int[] data)
    {
        data[0] = 1;
    }
}
