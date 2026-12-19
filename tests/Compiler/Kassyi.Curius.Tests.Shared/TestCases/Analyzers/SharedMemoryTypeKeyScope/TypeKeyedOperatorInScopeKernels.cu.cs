using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers.SharedMemoryTypeKeyScope;

public struct OperatorInScopeCell<T> where T : unmanaged
{
    public int Lane;

    public static implicit operator long(OperatorInScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane];
    }

    public static explicit operator int(OperatorInScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane];
    }

    // The conversion runs in the scope of its own closed struct
    public static explicit operator short(OperatorInScopeCell<T> cell) => (short)(int)cell;

    public static bool operator true(OperatorInScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane] > 0;
    }

    public static bool operator false(OperatorInScopeCell<T> cell)
    {
        var memory = new SharedMemory<int>(32);
        return memory[cell.Lane] <= 0;
    }
}

// A conversion that reaches no declaration needs no scope, wherever it is used
public struct OperatorPlainCell
{
    public int Lane;

    public static implicit operator long(OperatorPlainCell cell) => cell.Lane * 2;

    public static explicit operator int(OperatorPlainCell cell) => cell.Lane;
}

// A conversion of a generic struct that declares no SharedMemory<T> needs no scope either
public struct OperatorPlainGenericCell<T> where T : unmanaged
{
    public int Lane;

    public static implicit operator long(OperatorPlainGenericCell<T> cell) => cell.Lane * 2;
}

public static partial class TypeKeyedOperatorInScopeKernels
{
    [GpuDeviceFunction]
    public static long Widen(long value) => value;

    // The copy of a kernel wraps each of these uses
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer-only case")]
    public static void WrappedUsesKernel(long[] output)
    {
        int lane = ThreadIndex.X;
        var cell = new OperatorInScopeCell<byte> { Lane = lane };
        long implicitValue = cell;
        long cast = (int)cell;
        long argument = Widen(cell);
        long viaMember = new OperatorInScopeCell<short> { Lane = lane };
        long chosen = cell ? 1L : 2L;
        if (cell)
        {
            chosen += 1;
        }

        while (cell)
        {
            break;
        }

        output[ThreadIndex.X] = implicitValue + cast + argument + viaMember + chosen;
    }

    // A lifted conversion is one expression too: the copy wraps it
    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer-only case")]
    public static void LiftedConversionKernel(long[] output)
    {
        int lane = ThreadIndex.X;
        OperatorInScopeCell<byte>? cell = new OperatorInScopeCell<byte> { Lane = lane };
        long? value = cell;
        output[ThreadIndex.X] = value ?? -1;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Analyzer-only case")]
    public static void PlainConversionKernel(long[] output)
    {
        int lane = ThreadIndex.X;
        var plain = new OperatorPlainCell { Lane = lane };
        var generic = new OperatorPlainGenericCell<byte> { Lane = lane };
        foreach (long value in new[] { plain })
        {
            output[ThreadIndex.X] += value;
        }

        long lifted = plain;
        OperatorPlainCell? nullable = plain;
        long? liftedNullable = nullable;
        long fromGeneric = generic;
        output[ThreadIndex.X] += lifted + (int)plain + (liftedNullable ?? 0) + fromGeneric;
    }
}
