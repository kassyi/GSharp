// ReSharper disable All
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

public struct IndexGrid
{
    public int Width;

    public int this[int x] => Width + x;
}

// A getter and a setter on the same indexer
public struct IndexPair
{
    public int A;
    public int B;

    public int this[int i]
    {
        get => i == 0 ? A : B;
        set
        {
            if (i == 0)
            {
                A = value;
            }
            else
            {
                B = value;
            }
        }
    }
}

public struct IndexTwoArguments
{
    public int Width;

    public int this[int x, int y] => y * Width + x;
}

// Two indexers whose accessors take the same C++ parameter types: told apart by the accessor name and the order of
// declaration, not by C++ overload resolution (the call that C# binds is the call that runs)
public struct IndexOverloads
{
    public int this[ushort i] => 1;

    public int this[int i] => 2;

    public int this[int i, int j] => i * 10 + j;
}

// A getter that changes the struct: C# calls it on a copy of a readonly receiver
public struct IndexMutatingGetter
{
    public int Count;

    public int this[int i]
    {
        get
        {
            Count++;
            return Count * 100 + i;
        }
    }
}

// An optional parameter that the access omits
public struct IndexOptional
{
    public int Base;

    public int this[int i, int step = 10] => Base + i * step;
}

public struct IndexRenamed
{
    public int V;

    [System.Runtime.CompilerServices.IndexerName("Cell")]
    public int this[int i] => V + i * 2;
}

// A readonly struct whose getter writes memory that the struct only points to: a caller sees the write
public readonly struct IndexWritingGetter
{
    public readonly int[] Data;
    public readonly int Base;

    public IndexWritingGetter(int[] data, int baseIndex)
    {
        Data = data;
        Base = baseIndex;
    }

    public int this[int i]
    {
        get
        {
            Data[Base + 1] += 1;
            return Data[Base + i];
        }
    }
}

// A getter that changes the struct, read on a receiver that is a value
public struct IndexCountingCell
{
    public int A;

    public int this[int i]
    {
        get
        {
            A++;
            return A * 10 + i;
        }
    }
}

// A getter that changes the struct, read on a field of a struct that is a value: C# changes the copy only
public struct IndexHolder
{
    public IndexCountingCell Inner;

    public IndexCountingCell Auto { get; set; }
}

public struct IndexHolderOuter
{
    public IndexHolder HAuto { get; set; }
}

// An element of an inline array of structs: a value when the array is, a variable otherwise
[InlineArray(2)]
public struct IndexCellBuffer
{
    private IndexCountingCell _first;
}

public struct IndexBufferHolder
{
    public IndexCellBuffer Buffer;
}

public interface IIndexProbe
{
    int this[int i] { get; }
}

// Indexers that no kernel calls and that a device function cannot be: the struct still compiles
public struct IndexUnusedForms : IIndexProbe
{
    public int V;

    int IIndexProbe.this[int i] => V + i;

    public int this[string key] => key.Length;

    public object this[int i] => null;
}

// Indexers with a parameter or a result of a value type the device has no type for (decimal, DateTime) that no kernel
// calls: the struct still compiles
public struct IndexUnusedValueTypes
{
    public int V;

    public int this[decimal d] => V;

    public int this[System.DateTime d] => V;

    public decimal this[long i] => V;
}

// A readonly indexer whose setter writes memory that the struct only points to: C# calls it on an in receiver
public struct IndexReadonlySetterCell
{
    public int[] Data;
    public int Base;

    public readonly int this[int i]
    {
        get => Data[Base + i];
        set => Data[Base + i] = value;
    }
}

/// <summary>
/// Indexers of structs. Each thread <c>t</c> builds its structs from its index and writes its results to
/// <c>output</c>; <see cref="StructIndexerTests"/> holds the expected values.
/// </summary>
public static partial class StructIndexerKernels
{
    [GpuDeviceFunction]
    public static int ReadThroughIn(in IndexMutatingGetter probe) => probe[1];

    [GpuKernel]
    public static void IndexGridKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var grid = new IndexGrid { Width = 10 };
        output[t] = grid[t];
    }

    [GpuKernel]
    public static void IndexPairKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var pair = new IndexPair { A = t, B = -t };
        pair[1] = 7;
        output[t] = pair[0] * 100 + pair[1];
    }

    [GpuKernel]
    public static void IndexTwoArgumentsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var grid = new IndexTwoArguments { Width = 10 + t };
        output[2 * t] = grid[1, 2];
        output[2 * t + 1] = grid[y: 2, x: 3];
    }

    [GpuKernel]
    public static void IndexOverloadsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var overloads = new IndexOverloads();
        char c = 'a';
        ushort u = (ushort)t;
        int i = t;
        output[4 * t] = overloads[c];
        output[4 * t + 1] = overloads[u];
        output[4 * t + 2] = overloads[i];
        output[4 * t + 3] = overloads[i, 1];
    }

    [GpuKernel]
    public static void IndexReadonlyReceiverKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var probe = new IndexMutatingGetter { Count = t };
        int first = ReadThroughIn(in probe);
        int second = ReadThroughIn(in probe);
        output[3 * t] = first;
        output[3 * t + 1] = second;
        output[3 * t + 2] = probe.Count;
    }

    [GpuKernel]
    public static void IndexOptionalAndNameKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var optional = new IndexOptional { Base = t };
        var renamed = new IndexRenamed { V = t };
        output[3 * t] = optional[1];
        output[3 * t + 1] = optional[1, 5];
        output[3 * t + 2] = renamed[2];
    }

    [GpuKernel]
    public static void IndexArgumentOrderKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var grid = new IndexTwoArguments { Width = 100 };
        int n = t;
        // The arguments read and write n, so C++ would not give the order of the index
        output[t] = grid[n++, n++];
    }

    [GpuDeviceFunction]
    public static int CombineReads(int first, int second) => first * 1000 + second;

    [GpuDeviceFunction]
    public static int ReadFirst(IndexWritingGetter reader) => reader[0];

    [GpuKernel]
    public static void IndexGetterWritesKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        data[2 * t] = t;
        data[2 * t + 1] = 100 + t;
        var reader = new IndexWritingGetter(data, 2 * t);
        // C# reads the first argument before the getter of the second runs
        output[3 * t] = CombineReads(reader.Data[reader.Base + 1], reader[0]);
        output[3 * t + 1] = CombineReads(reader.Data[reader.Base + 1], ReadFirst(reader));
        output[3 * t + 2] = data[2 * t + 1];
    }

    [GpuKernel]
    public static void IndexValueReceiverKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var a = new IndexCountingCell { A = t };
        var b = new IndexCountingCell { A = t + 10 };
        bool even = t % 2 == 0;
        // The receiver of each read is a value: the getter changes its copy, not a or b
        output[6 * t] = (even ? a : b)[1];
        output[6 * t + 1] = a.A;
        output[6 * t + 2] = b.A;
        output[6 * t + 3] = (even ? a : b)[1];
        output[6 * t + 4] = (a = b)[1];
        output[6 * t + 5] = a.A;
    }

    [GpuKernel]
    public static void IndexUnusedFormsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var unused = new IndexUnusedForms { V = t };
        output[t] = unused.V * 3 + 1;
    }

    [GpuKernel]
    public static void IndexFieldOfValueReceiverKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h1 = new IndexHolder { Inner = new IndexCountingCell { A = t } };
        var h2 = new IndexHolder { Inner = new IndexCountingCell { A = t + 10 } };
        bool even = t % 2 == 0;
        // (even ? h1 : h2) and the value of an auto property are values, so is their Inner: the getter changes a copy
        output[8 * t] = (even ? h1 : h2).Inner[1];
        output[8 * t + 1] = h1.Inner.A * 100 + h2.Inner.A;
        var h3 = new IndexHolder();
        h3.Auto = new IndexCountingCell { A = t + 20 };
        output[8 * t + 2] = h3.Auto[2];
        output[8 * t + 3] = h3.Auto.A;
        var x = new IndexHolderOuter { HAuto = new IndexHolder { Inner = new IndexCountingCell { A = t + 30 } } };
        output[8 * t + 4] = x.HAuto.Inner[3];
        output[8 * t + 5] = x.HAuto.Inner.A;
        // the field of a variable is a variable: the getter changes h1 itself
        output[8 * t + 6] = h1.Inner[1];
        output[8 * t + 7] = h1.Inner.A;
    }

    [GpuKernel]
    public static void IndexUnusedValueTypesKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var unused = new IndexUnusedValueTypes { V = t };
        output[t] = unused.V * 3 + 1;
    }

    [GpuKernel]
    public static void IndexInlineArrayReceiverKernel(int[] output)
    {
        int t = ThreadIndex.X;
        bool even = t % 2 == 0;
        var h1 = new IndexBufferHolder();
        h1.Buffer[0] = new IndexCountingCell { A = t };
        var h2 = new IndexBufferHolder();
        h2.Buffer[0] = new IndexCountingCell { A = t + 10 };
        // an element of the inline array of a value is a value: the getter changes a copy
        output[4 * t] = (even ? h1 : h2).Buffer[0][1];
        output[4 * t + 1] = h1.Buffer[0].A * 100 + h2.Buffer[0].A;
        // an element of the inline array of a variable is a variable
        output[4 * t + 2] = h1.Buffer[0][2];
        output[4 * t + 3] = h1.Buffer[0].A;
    }

    [GpuKernel]
    public static unsafe void IndexPointerReceiverKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var holder = new IndexHolder { Inner = new IndexCountingCell { A = t } };
        IndexHolder* holderPointer = &holder;
        // a pointer indirection is a variable: the getter changes holder itself
        output[8 * t] = holderPointer->Inner[1];
        output[8 * t + 1] = holder.Inner.A;
        output[8 * t + 2] = (*holderPointer).Inner[2];
        output[8 * t + 3] = holder.Inner.A;
        var cell = new IndexCountingCell { A = t + 10 };
        IndexCountingCell* cellPointer = &cell;
        output[8 * t + 4] = (*cellPointer)[1];
        output[8 * t + 5] = cell.A;
        output[8 * t + 6] = cellPointer[0][1];
        output[8 * t + 7] = cell.A;
    }

    [GpuDeviceFunction]
    public static void WriteThroughIn(in IndexReadonlySetterCell cell, int value)
    {
        cell[1] = value;
    }

    [GpuKernel]
    public static void IndexReadonlySetterInReceiverKernel(int[] data, int[] output)
    {
        int t = ThreadIndex.X;
        var cell = new IndexReadonlySetterCell { Data = data, Base = 2 * t };
        // The setter is readonly, so C# calls it on the in parameter itself; it writes the array the cell points to
        WriteThroughIn(in cell, 50 + t);
        output[t] = cell[1] + cell[0];
    }
}
