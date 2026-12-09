// ReSharper disable All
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
}
