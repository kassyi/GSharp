// ReSharper disable All
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Core;

/// <summary>
/// A generic struct whose members declare a <c>SharedMemory&lt;int&gt;</c> each (#543). A declaration in a member of
/// a generic struct is one buffer per closed struct type, as the buffer of a member function of a class template on
/// CUDA. The struct writes or reads its buffer by the mode its fields hold.
/// </summary>
public partial struct SharedGenericCell<T> where T : unmanaged
{
    public bool Write;
    public int Lane;
    public int Input;
    public int Output;

    public int Cell
    {
        get
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = Input;
                return 0;
            }

            return memory[Lane];
        }
    }

    public int Stored
    {
        set
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = value;
            }
            else
            {
                Output = memory[Lane];
            }
        }
    }

    // A static method is emitted once for the struct definition, so its buffer is one for every closed type
    [GpuDeviceFunction]
    public static int StaticCell(bool write, int lane, int input)
    {
        var memory = new SharedMemory<int>(32);
        if (write)
        {
            memory[lane] = input;
            return 0;
        }

        return memory[lane];
    }

}

/// <summary>
/// A struct that is not generic but sits in a generic one: <c>Outer&lt;byte&gt;.Inner</c> and
/// <c>Outer&lt;short&gt;.Inner</c> are two types, so two buffers (#543).
/// </summary>
public struct SharedGenericOuter<T> where T : unmanaged
{
    public struct Inner
    {
        public bool Write;
        public int Lane;
        public int Input;

        public int Cell
        {
            get
            {
                var memory = new SharedMemory<int>(32);
                if (Write)
                {
                    memory[Lane] = Input;
                    return 0;
                }

                return memory[Lane];
            }
        }
    }
}

/// <summary>
/// A non-generic struct with the same members, to show that the key of a non-generic struct does not change (#543).
/// </summary>
public struct SharedPlainCell
{
    public bool Write;
    public int Lane;
    public int Input;

    public int Cell
    {
        get
        {
            var memory = new SharedMemory<int>(32);
            if (Write)
            {
                memory[Lane] = Input;
                return 0;
            }

            return memory[Lane];
        }
    }
}

/// <summary>
/// Kernels that write a generic struct member through one closed type, write it through another, and read it back
/// through the first (#543). Each thread uses its own element and a barrier separates the phases.
/// </summary>
public static partial class SharedMemoryGenericStructKernels
{
    // 100 + lane is what the first closed type wrote; 200 + lane is what the second one wrote
    [GpuKernel]
    public static void GetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<short>);
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    [GpuKernel]
    public static void SetterKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        first.Stored = 100 + lane;
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<short>);
        second.Write = true;
        second.Lane = lane;
        second.Stored = 200 + lane;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        read.Stored = 0;
        output[lane] = read.Output;
    }

    // The later closed type's value is what the first one reads back: the static method has one buffer
    [GpuKernel]
    public static void StaticMethodKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        int bad = SharedGenericCell<byte>.StaticCell(true, lane, 100 + lane);
        Gpu.SyncThreads();

        bad += SharedGenericCell<short>.StaticCell(true, lane, 200 + lane);
        Gpu.SyncThreads();

        output[lane] = SharedGenericCell<byte>.StaticCell(false, lane, 0) + bad;
    }

    [GpuKernel]
    public static void NestedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericOuter<byte>.Inner);
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        var second = default(SharedGenericOuter<short>.Inner);
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        var read = default(SharedGenericOuter<byte>.Inner);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    // The same closed type twice: its one buffer holds the later value
    [GpuKernel]
    public static void SameClosedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var first = default(SharedGenericCell<byte>);
        first.Write = true;
        first.Lane = lane;
        first.Input = 100 + lane;
        int bad = first.Cell;
        Gpu.SyncThreads();

        var second = default(SharedGenericCell<byte>);
        second.Write = true;
        second.Lane = lane;
        second.Input = 200 + lane;
        bad += second.Cell;
        Gpu.SyncThreads();

        var read = default(SharedGenericCell<byte>);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }

    // A use inside a use: sink.Stored = r.Cell runs the getter of r in the scope of its own closed type, then the setter
    // of sink in its own. Both are byte, so r.Cell reads what w wrote
    [GpuKernel]
    public static void NestedUseSameClosedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var w = default(SharedGenericCell<byte>);
        w.Write = true;
        w.Lane = lane;
        w.Input = 100 + lane;
        int bad = w.Cell;
        Gpu.SyncThreads();

        var r = default(SharedGenericCell<byte>);
        r.Lane = lane;
        var sink = default(SharedGenericCell<byte>);
        sink.Lane = lane;
        sink.Write = true;
        sink.Stored = r.Cell;
        Gpu.SyncThreads();

        var q = default(SharedGenericCell<byte>);
        q.Lane = lane;
        q.Stored = 0;
        output[lane] = q.Output + bad;
    }

    // r is a short cell, which wrote 200 + lane; sink is a byte cell that stores what r reads
    [GpuKernel]
    public static void NestedUseOtherClosedTypeKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var w = default(SharedGenericCell<byte>);
        w.Write = true;
        w.Lane = lane;
        w.Input = 100 + lane;
        int bad = w.Cell;
        Gpu.SyncThreads();

        var w2 = default(SharedGenericCell<short>);
        w2.Write = true;
        w2.Lane = lane;
        w2.Input = 200 + lane;
        bad += w2.Cell;
        Gpu.SyncThreads();

        var r = default(SharedGenericCell<short>);
        r.Lane = lane;
        var sink = default(SharedGenericCell<byte>);
        sink.Lane = lane;
        sink.Write = true;
        sink.Stored = r.Cell;
        Gpu.SyncThreads();

        var q = default(SharedGenericCell<byte>);
        q.Lane = lane;
        q.Stored = 0;
        output[lane] = q.Output + bad;
    }

    // A device function without a barrier reads the getter of the same closed type that the kernel wrote through
    [GpuDeviceFunction]
    public static int ReadCellInDeviceFunction(int lane)
    {
        var r = default(SharedGenericCell<byte>);
        r.Lane = lane;
        return r.Cell;
    }

    [GpuKernel]
    public static void DeviceFunctionUseKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var w = default(SharedGenericCell<byte>);
        w.Write = true;
        w.Lane = lane;
        w.Input = 100 + lane;
        int bad = w.Cell;
        Gpu.SyncThreads();

        output[lane] = ReadCellInDeviceFunction(lane) + bad;
    }

    // A non-generic struct: one buffer per declaration, as before
    [GpuKernel]
    public static void NonGenericKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var write = default(SharedPlainCell);
        write.Write = true;
        write.Lane = lane;
        write.Input = 100 + lane;
        int bad = write.Cell;
        Gpu.SyncThreads();

        var read = default(SharedPlainCell);
        read.Lane = lane;
        output[lane] = read.Cell + bad;
    }
}
