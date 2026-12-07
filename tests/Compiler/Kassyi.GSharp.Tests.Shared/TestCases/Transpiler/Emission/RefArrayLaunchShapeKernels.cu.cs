#nullable enable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.TestCases.Emission;

[SkipSnapshotConsistency("Launcher shapes of ref and out array parameters checked line by line by EmissionShapeTests")]
public static partial class RefArrayLaunchShapeKernels
{
    // A ref array that the kernel assigns and an out array of another element type: both go through a slot (ordinals 2
    // and 3), and the arrays before them are what they may get
    [GpuKernel]
    public static void SlotKernel(int[] first, float[] second, ref int[] a, out float[] dst)
    {
        a = first;
        dst = second;
    }

    // A ref array that is never assigned and an out array of another element type: no slot is shared, and a kernel with
    // an out array of a ref array's type may be passed one variable for both
    [GpuKernel]
    public static void OutBesideRefKernel(out int[] dst, ref int[] source, int[] other)
    {
        dst = other;
        source[0] = 1;
    }

    // An out Nullable: its slot is 24 bytes, and the marker is in its array, whether or not it has a value
    [GpuKernel]
    public static void NullableOutKernel(Memory<int> other, out Memory<int>? m)
    {
        m = other;
    }

    // A ref array at ordinal 1 and a struct argument that holds an array: an empty ref array that is the array the struct
    // holds takes the plain empty address
    [GpuKernel]
    public static void HeldKernel(int[] first, ref int[] a, ShapeHolder holder)
    {
        a = holder.Items;
        first[0] = 1;
    }

    // No slot: the launchers are the ones every kernel has
    [GpuKernel]
    public static void NoSlotKernel(int[] first, int[] second)
    {
        first[0] = second[0];
    }
}

public struct ShapeHolder
{
    public int[] Items;
}
