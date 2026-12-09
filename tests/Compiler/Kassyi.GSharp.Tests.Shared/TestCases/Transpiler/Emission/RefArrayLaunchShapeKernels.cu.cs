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

    // A ref array at ordinal 1 and a struct argument that holds an array: the launch has a table of regions, whose
    // addresses of empty arrays the struct's Marshal_ and the array arguments share
    [GpuKernel]
    public static void HeldKernel(int[] first, ref int[] a, ShapeHolder holder)
    {
        a = holder.Items;
        first[0] = 1;
    }

    // The array that a struct holds four structs deep, through a Nullable field, and in a Nullable struct argument: the
    // launcher does not name it, the table finds it by its object
    [GpuKernel]
    public static void HeldDeepKernel(int[] first, ref int[] a, ShapeDeep4 deep)
    {
        a = deep.A.B.C.Items;
        first[0] = 1;
    }

    // Two fields of one struct type
    [GpuKernel]
    public static void HeldTwinKernel(int[] first, ref int[] a, ShapeTwin twin)
    {
        a = twin.B.Items;
        first[0] = 1;
    }

    [GpuKernel]
    public static void HeldNullableFieldKernel(int[] first, ref int[] a, ShapeNullableHolder holder)
    {
        a = first;
        first[0] = holder.Inner.HasValue ? 1 : 0;
    }

    [GpuKernel]
    public static void HeldNullableArgumentKernel(int[] first, ref int[] a, ShapeHolder? holder)
    {
        a = first;
        first[0] = holder.HasValue ? 1 : 0;
    }

    // A struct that holds a segment: its empty view takes the address of its array and offset from the same table
    [GpuKernel]
    public static void HeldSegmentKernel(int[] first, ref int[] a, ShapeSegmentHolder holder)
    {
        a = first;
        first[0] = holder.Items.Count;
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

public struct ShapeDeep1
{
    public int[] Items;
}

public struct ShapeDeep2
{
    public ShapeDeep1 C;
}

public struct ShapeDeep3
{
    public ShapeDeep2 B;
}

public struct ShapeDeep4
{
    public ShapeDeep3 A;
}

public struct ShapeTwin
{
    public ShapeHolder A;
    public ShapeHolder B;
}

public struct ShapeNullableHolder
{
    public ShapeHolder? Inner;
}

public struct ShapeSegmentHolder
{
    public ArraySegment<int> Items;
}
