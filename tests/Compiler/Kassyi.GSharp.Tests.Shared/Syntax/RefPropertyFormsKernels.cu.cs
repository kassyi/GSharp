#nullable enable
using Kassyi.GSharp.Core;
#pragma warning disable CS0436 // The compiler assemblies also define UnscopedRefAttribute; the source definition below wins
using System.Diagnostics.CodeAnalysis;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A struct with ref-returning properties of several element types, some with a side effect.</summary>
public partial struct RefPropertyMixedHolder
{
    public int[] Data;
    public float[] Floats;
    public bool[] Flags;
    public int Index;

    /// <summary>A getter with a side effect.</summary>
    public ref int Next => ref Data[Index++];

    public ref float FloatNext => ref Floats[Index++];

    public ref bool FlagNext => ref Flags[Index++];

    /// <summary>A getter without side effects whose location depends on an element of the array.</summary>
    public ref int At => ref Data[Data[0]];

    /// <summary>A getter without side effects whose location depends on a field.</summary>
    public ref int Pure => ref Data[Index];

    public ref float FloatPure => ref Floats[Index];

    public ref float FloatAt => ref Floats[(int)Floats[0]];

    public readonly ref int First => ref Data[0];

    /// <summary>A computed property whose value reads an element of the array.</summary>
    public int Val => Data[0];

    /// <summary>Names the ref properties without a receiver.</summary>
    [GpuDeviceFunction]
    public void Bump()
    {
        Next += 1;
        Next++;
    }
}

/// <summary>A struct that returns a reference to its own field.</summary>
public struct RefPropertyCell
{
    public int V;

    [UnscopedRef]
    public ref int P => ref V;
}

/// <summary>More forms of a write through a ref-returning struct property.</summary>
public static partial class RefPropertyFormsKernels
{
    [GpuKernel]
    public static void SimpleAssignmentKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = t * 4;
        holder.Next = holder.Index;
        o[t] = holder.Index;
    }

    [GpuKernel]
    public static void StepAsValueKernel(int[] data, int[] o, int[] o2, int[] o3)
    {
        int t = ThreadIndex.X;
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = t * 4;
        o[t] = holder.Next++;
        o2[t] = ++holder.Next;
        o3[t] = holder.Index;
    }

    [GpuKernel]
    public static void FloatAndBoolKernel(float[] floats, bool[] flags, int[] o)
    {
        int t = ThreadIndex.X;
        RefPropertyMixedHolder holder = default;
        holder.Floats = floats;
        holder.Flags = flags;
        holder.Index = t * 4;
        holder.FloatNext += 1.5f;
        holder.FloatNext *= 2f;
        holder.FlagNext ^= true;
        holder.FlagNext &= false;
        o[t] = holder.Index;
    }

    [GpuKernel]
    public static void ValueChangesTheLocationKernel(int[] data, float[] floats, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Floats = floats;
        holder.Index = 0;
        holder.Pure += (holder.Index = 2);
        holder.Index = 0;
        holder.FloatPure += (holder.Index = 2);
        o[0] = holder.Index;
    }

    [GpuKernel]
    public static void ValueChangesTheArrayKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.At += (data[0] = 2);
        o[0] = data[0];
    }

    [GpuKernel]
    public static void FloatValueChangesTheArrayKernel(float[] floats, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Floats = floats;
        holder.FloatAt += (floats[0] = 2f);
        o[0] = (int)floats[0];
    }

    [GpuKernel]
    public static void ReceiverFormsKernel(int[] data, int[] o)
    {
        RefPropertyHolder holder;
        holder.Data = data;
        holder.Index = 0;
        AddOne(in holder);
        ref readonly int view = ref holder.CurrentReadOnly;
        o[0] = view + ReadIn(in holder.CurrentReadOnly);
        RefPropertyMixedHolder mixed = default;
        mixed.Data = data;
        mixed.First += 10;
        o[1] = data[0];
    }

    [GpuKernel]
    public static void ImplicitThisKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = t * 4;
        holder.Bump();
        o[t] = holder.Index;
    }

    [GpuKernel]
    public static void OwnFieldKernel(int[] o)
    {
        int t = ThreadIndex.X;
        RefPropertyCell cell = default;
        cell.P += 5;
        cell.P++;
        o[t] = cell.V;
    }

    [GpuKernel]
    public static void ReadOperandKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = 0;
        o[0] = holder.Pure + (data[0] = 5);
    }

    [GpuKernel]
    public static void ComputedOperandKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        o[0] = holder.Val + (data[0] = 5);
    }

    [GpuKernel]
    public static void InReceiverSideEffectKernel(int[] data, int[] o)
    {
        RefPropertyMixedHolder holder = default;
        holder.Data = data;
        holder.Index = 0;
        AddViaIn(in holder);
        o[0] = holder.Index;
    }

    [GpuDeviceFunction]
    public static void AddViaIn(in RefPropertyMixedHolder holder) => holder.Next += 1;

    [GpuDeviceFunction]
    public static void AddOne(in RefPropertyHolder holder) => holder.Current += 1;

    [GpuDeviceFunction]
    public static int ReadIn(in int value) => value * 2;
}
