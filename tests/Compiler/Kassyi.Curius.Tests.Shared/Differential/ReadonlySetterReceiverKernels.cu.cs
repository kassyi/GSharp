using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A struct whose set accessors are readonly, which C# lets run on a readonly variable (an <c>in</c> parameter, a
/// <c>ref readonly</c> local, an element of a <see cref="ReadOnlySpan{T}"/>): they write through <see cref="Data"/>, never
/// the struct itself. <see cref="Counted"/> has a getter that changes the struct.
/// </summary>
public partial struct ReadonlySetterCell
{
    public int[] Data;
    public int Slot;
    public int Reads;

    public readonly int Value
    {
        get => Data[Slot];
        set => Data[Slot] = value;
    }

    public int Counted
    {
        get
        {
            Reads++;
            return Data[Slot];
        }
        readonly set => Data[Slot] = value;
    }

    [GpuDeviceFunction]
    public readonly void SetThis(int v)
    {
        this.Value = v;
    }

    [GpuDeviceFunction]
    public readonly void SetBare(int v)
    {
        Value = v;
    }
}

/// <summary>A struct that holds a <see cref="ReadonlySetterCell"/> in a readonly field.</summary>
public partial struct ReadonlySetterHolder
{
    public readonly ReadonlySetterCell Cell;

    public ReadonlySetterHolder(ReadonlySetterCell cell)
    {
        Cell = cell;
    }
}

/// <summary>
/// Differential kernels for the assignment of a property whose set accessor is readonly, through a variable that C#
/// does not let a method change.
/// </summary>
public static partial class ReadonlySetterReceiverKernels
{
    /// <summary>The columns of every kernel of this class: one row of this many values for each thread.</summary>
    public static readonly string[] Columns = ["c0", "c1", "c2", "c3", "c4", "c5", "c6", "c7"];

    private const int ColumnCount = 8;

    [GpuDeviceFunction]
    private static void AssignIn(in ReadonlySetterCell r, int v)
    {
        r.Value = v;
    }

    [GpuDeviceFunction]
    private static void AddIn(in ReadonlySetterCell r, int v)
    {
        r.Value += v;
    }

    [GpuDeviceFunction]
    private static void IncrementIn(in ReadonlySetterCell r)
    {
        r.Value++;
    }

    [GpuDeviceFunction]
    private static void DivideIn(in ReadonlySetterCell r, int d)
    {
        r.Value /= d;
    }

    [GpuDeviceFunction]
    private static int DeconstructIn(in ReadonlySetterCell r)
    {
        int other;
        (r.Value, other) = (3, 4);
        return other;
    }

    [GpuDeviceFunction]
    private static void AssignRefReadOnly(ref readonly ReadonlySetterCell r, int v)
    {
        r.Value = v;
    }

    [GpuDeviceFunction]
    private static void AssignInHolder(in ReadonlySetterHolder h, int v)
    {
        h.Cell.Value = v;
    }

    // Each form of assignment of an in parameter, on its own slot of the row of the thread. a seeds the slots
    [GpuKernel]
    public static void InParameterKernel(int[] a, ReadonlySetterCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        for (int c = 0; c < ColumnCount; c++)
        {
            cells[row + c].Data[row + c] = a[t] % 1000 + c;
        }

        AssignIn(in cells[row + 0], 77);
        AddIn(in cells[row + 1], 5);
        IncrementIn(in cells[row + 2]);
        DivideIn(in cells[row + 3], 3);
        cells[row + 5].Data[row + 5] = DeconstructIn(in cells[row + 4]);
        AssignRefReadOnly(in cells[row + 6], 78);
        AddIn(in cells[row + 7], -9);
    }

    // Each kind of readonly variable that holds the receiver, on its own slot of the row of the thread
    [GpuKernel]
    public static void EachReceiverKernel(int[] a, ReadonlySetterCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        for (int c = 0; c < ColumnCount; c++)
        {
            cells[row + c].Data[row + c] = a[t] % 1000 + c;
        }

        ref readonly ReadonlySetterCell local = ref cells[row + 0];
        local.Value = 7;

        foreach (ref readonly ReadonlySetterCell each in cells.AsSpan(row + 1, 1))
        {
            each.Value += 8;
        }

        ReadOnlySpan<ReadonlySetterCell> span = cells.AsSpan(row + 2, 1);
        span[0].Value = 9;

        var holder = new ReadonlySetterHolder(cells[row + 3]);
        AssignInHolder(in holder, 10);

        cells[row + 4].SetThis(11);
        cells[row + 5].SetBare(12);
        cells[row + 6].Value = 13;
        cells[row + 7].Value++;
    }

    // A getter that changes the struct runs on the variable of a writable receiver (an element, a ref local), before the
    // readonly setter: a compound assignment and ++ change it, a simple assignment does not run the getter. The even
    // columns hold the value, the odd ones how many times the getter changed the receiver itself
    [GpuKernel]
    public static void MutatingGetterKernel(int[] a, ReadonlySetterCell[] cells, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int row = t * ColumnCount;
        for (int c = 0; c < ColumnCount; c++)
        {
            cells[row + c].Data[row + c] = a[t] % 1000 + c;
        }

        cells[row + 0].Counted += 5;
        cells[row + 0].Data[row + 1] = cells[row + 0].Reads;
        cells[row + 2].Counted = 9;
        cells[row + 2].Data[row + 3] = cells[row + 2].Reads;
        cells[row + 4].Counted++;
        cells[row + 4].Data[row + 5] = cells[row + 4].Reads;
        ref ReadonlySetterCell writable = ref cells[row + 6];
        writable.Counted += 2;
        writable.Data[row + 7] = writable.Reads;
    }
}
