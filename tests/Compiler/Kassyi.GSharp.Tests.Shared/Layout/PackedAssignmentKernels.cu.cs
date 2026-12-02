using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedItem
{
    public byte B;
    public int I;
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
