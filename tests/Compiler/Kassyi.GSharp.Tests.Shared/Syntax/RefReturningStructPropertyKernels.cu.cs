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

    /// <summary>A getter with a side effect: each evaluation moves to the next element.</summary>
    public ref int Next => ref Data[Index++];
}

/// <summary>A struct whose properties return a pointer location: a read-only reference to a pointer.</summary>
public unsafe struct PointerRefHolder
{
    public int** Ptr;

    public ref readonly int* P => ref *Ptr;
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

    /// <summary>The getter of a ref-returning property runs once for a compound assignment and for a step.</summary>
    [GpuKernel]
    public static void RefPropertySideEffectKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        RefPropertyHolder holder;
        holder.Data = data;
        holder.Index = t * 4;
        holder.Next += 1;
        holder.Next++;
        holder.Next *= 3;
        o[t] = holder.Index;
    }

    /// <summary>The call that picks the location of a ref-returning device function runs once for a compound assignment.</summary>
    [GpuKernel]
    public static void RefFunctionSideEffectKernel(int[] data, int[] o)
    {
        int t = ThreadIndex.X;
        int i = t * 4;
        Pick(data, NextIndex(ref i)) += 1;
        Pick(data, NextIndex(ref i))++;
        Pick(data, NextIndex(ref i)) *= 3;
        o[t] = i;
    }

    [GpuDeviceFunction]
    public static ref int Pick(int[] data, int index) => ref data[index];

    [GpuDeviceFunction]
    public static int NextIndex(ref int i) => i++;

    /// <summary>A ref readonly pointer returned by a property, a device function and a local function.</summary>
    [GpuKernel]
    public static unsafe void RefReadOnlyPointerKernel(int[] o)
    {
        int v = 9;
        int* pv = &v;
        int** pp = &pv;
        var holder = new PointerRefHolder { Ptr = pp };
        o[0] = *holder.P + *ReadPointer(pp);

        ref readonly int* LocalRead() => ref *pp;
        o[1] = *LocalRead();
    }

    [GpuDeviceFunction]
    public static unsafe ref readonly int* ReadPointer(int** pointers) => ref *pointers;
}
