#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A struct whose properties return a location: an element of an array it holds.</summary>
public struct RefPropertyHolder
{
    public int[] Data;
    public int Index;

    public ref int Current => ref Data[Index];

    public ref readonly int CurrentReadOnly => ref Data[Index];
}

/// <summary>A write through a ref-returning struct property is a write to the location it returns.</summary>
public static partial class RefReturningStructPropertyKernels
{
    [GpuKernel]
    public static void RefPropertyKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        RefPropertyHolder holder;
        holder.Data = data;
        holder.Index = t;
        holder.Current += 1;
        holder.Current *= 3;
        holder.Current++;
        ref int local = ref holder.Current;
        local += 100;
        Bump(ref holder.Current);
        o[t] = holder.Current + holder.CurrentReadOnly;
    }

    [GpuDeviceFunction]
    public static void Bump(ref int value) => value += 1000;
}
