using System.Numerics;
using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;
using Kassyi.ZeroAlloc.Linq;

namespace Kassyi.GSharp.Tests.Shared.Layout;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedItem
{
    public byte B;
    public int I;
}

// An auto-property, an int and a vector component after a byte: each is at an unaligned offset
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedExtra
{
    public byte A;
    public int P { get; set; }
    public int I;
    public Vector3 V;
}

// An array proxy at an odd offset
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedSource
{
    public byte A;
    public int[] Items;
}

// The constructor assigns to its own unaligned member, by the bare name and through this
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedSelfWriter
{
    public byte B;
    public int I;

    public PackedSelfWriter(int n)
    {
        B = 1;
        I = n;
        I += (I = 5);
        this.I += (this.I = 7);
    }
}

public static partial class PackedAssignmentKernels
{
    // The ref parameter points at an aligned struct; its member I is at an odd offset
    [GpuDeviceFunction]
    public static void BumpThroughRef(ref PackedExtra extra)
    {
        extra.I += (extra.I = 5);
    }

    [GpuKernel]
    public static void PackedRefParameterKernel(PackedExtra[] data)
    {
        int tid = ThreadIndex.X;
        var local = data[tid];
        BumpThroughRef(ref local);
        data[tid] = local;
    }

    [GpuKernel]
    public static void PackedAutoPropertyKernel(PackedExtra[] data)
    {
        int tid = ThreadIndex.X;
        int k = tid;
        data[k++].P = k;
    }

    [GpuKernel]
    public static void PackedVectorComponentKernel(PackedExtra[] data)
    {
        int tid = ThreadIndex.X;
        int k = tid;
        data[k++].V.X = k;
    }

    [GpuKernel]
    public static void PackedFusedSourceKernel(PackedSource[] data, int[] result)
    {
        int tid = ThreadIndex.X;
        result[tid] = data[0].Items.AsStackEnumerable().AsParallel().Sum();
    }

    [GpuKernel]
    public static void PackedConstructorKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = new PackedSelfWriter(data[tid]).I;
    }

    // Writes the element's int and returns 1: the right side of an assignment that interferes with its left side
    [GpuDeviceFunction]
    public static int Side(PackedItem[] items, int index)
    {
        items[index].I = 100;
        return 1;
    }

    [GpuKernel]
    public static void PackedCompoundAssignmentKernel(PackedItem[] items)
    {
        int tid = ThreadIndex.X;
        items[tid].I += Side(items, tid);
    }

    [GpuKernel]
    public static void PackedSimpleAssignmentKernel(PackedItem[] items)
    {
        int tid = ThreadIndex.X;
        items[tid].I = Side(items, tid) + 4;
    }

    [GpuKernel]
    public static void PackedDeconstructionKernel(PackedItem[] items)
    {
        int tid = ThreadIndex.X;
        (items[tid].I, items[tid].B) = (Side(items, tid), (byte)2);
    }
}
