using System.Runtime.InteropServices;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Layout;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PackedItem
{
    public byte B;
    public int I;
}

public static partial class PackedAssignmentKernels
{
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
