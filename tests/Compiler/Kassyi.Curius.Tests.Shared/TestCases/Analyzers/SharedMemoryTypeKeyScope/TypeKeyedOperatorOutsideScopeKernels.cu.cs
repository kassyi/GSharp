using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope;

// Each conversion and truth operator is one buffer per closed struct type on the GPU and the native CPU path
public struct OperatorScopeCell<T> where T : unmanaged
{
    public int Lane;

    public static implicit operator long(OperatorScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane];
    }

    public static explicit operator int(OperatorScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane];
    }

    // The conversion runs in the scope of its own closed struct, so it may use the struct's own type
    public static explicit operator short(OperatorScopeCell<T> cell) => (short)(int)cell;

    public static explicit operator byte(OperatorScopeCell<T> cell)
    {
        var other = new OperatorScopeCell<short> { Lane = cell.Lane };
        // CURI0128: the conversion runs in the scope of OperatorScopeCell<T>, not of OperatorScopeCell<short>
        return (byte)(int)other;
    }

    public static implicit operator OperatorScopeResult(OperatorScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return new OperatorScopeResult(memory[cell.Lane]);
    }

    public static bool operator true(OperatorScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane] > 0;
    }

    public static bool operator false(OperatorScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane] <= 0;
    }
}

public ref struct OperatorScopeResult
{
    public int Value;

    public OperatorScopeResult(int value) => Value = value;
}

public static partial class TypeKeyedOperatorOutsideScopeKernels
{
    // A foreach element has no expression of its own to wrap
    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ForeachElementKernel(OperatorScopeCell<byte>[] cells, long[] output)
    {
        long total = 0;
        // CURI0128: the element conversion has no expression of its own, so no scope can surround it
        foreach (long value in cells)
        {
            total += value;
        }

        output[ThreadIndex.X] = total;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void RefStructResultKernel(int[] output)
    {
        int lane = ThreadIndex.X;
        var cell = new OperatorScopeCell<byte> { Lane = lane };
        // CURI0128: a ref struct cannot be the type argument of the call that enters the scope
        OperatorScopeResult result = cell;
        output[ThreadIndex.X] = result.Value;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void SpreadElementKernel(OperatorScopeCell<byte>[] cells, long[] output)
    {
        // CURI0128: the element conversion of a spread has no expression of its own
        long[] copy = [.. cells];
        output[ThreadIndex.X] = copy[ThreadIndex.X];
    }
}
