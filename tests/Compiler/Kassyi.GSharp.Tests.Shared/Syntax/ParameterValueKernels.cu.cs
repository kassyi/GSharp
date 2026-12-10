#nullable enable
using System;
using System.Collections.Immutable;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>A struct that holds an array: the launcher marshals each element of an array of these.</summary>
public struct ArrayHolderElement
{
    public int[] Values;
    public int Offset;
}

/// <summary>A ref struct that holds plain values only.</summary>
public ref struct ValueOnlyRefStruct
{
    public int Count;
    public int Scale;
}

/// <summary>A struct nested in a ref struct that holds a fixed-size buffer.</summary>
public unsafe struct FixedBufferInner
{
    public fixed int Values[4];
}

/// <summary>A ref struct that holds a fixed-size buffer: inline storage, not a reference.</summary>
public unsafe ref struct FixedBufferRefStruct
{
    public fixed int Values[4];
    public int Count;
}

/// <summary>A ref struct whose field is a struct with a fixed-size buffer.</summary>
public ref struct NestedFixedBufferRefStruct
{
    public FixedBufferInner Inner;
    public int Count;
}

/// <summary>Kernel parameters whose type holds a reference without being an array of arrays.</summary>
public static partial class ParameterValueKernels
{
    [GpuKernel]
    public static void ArrayOfHoldersKernel(ArrayHolderElement[] holders, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = holders[t].Values[1] + holders[t].Offset;
    }

    [GpuKernel]
    public static void SpanOfHoldersKernel(Span<ArrayHolderElement> holders, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = holders[t].Values[1] + holders[t].Offset;
    }

    [GpuKernel]
    public static void ImmutableArrayOfHoldersKernel(ImmutableArray<ArrayHolderElement> holders, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = holders[t].Values[1] + holders[t].Offset;
    }

    [GpuKernel]
    public static void WriteHeldArrayKernel(ArrayHolderElement[] holders, int[] o)
    {
        int t = ThreadIndex.X;
        holders[t].Values[0] = 7 + t;
        holders[t].Offset = 9 + t;
        o[t] = holders[t].Offset;
    }

    [GpuKernel]
    public static void ValueOnlyRefStructKernel(ValueOnlyRefStruct holder, int[] o)
    {
        int t = ThreadIndex.X;
        o[t] = holder.Count * holder.Scale + t;
    }

    [GpuKernel]
    public static unsafe void FixedBufferRefStructKernel(FixedBufferRefStruct holder, int[] o)
    {
        o[0] = holder.Values[0] + holder.Values[3] + holder.Count;
    }

    [GpuKernel]
    public static unsafe void NestedFixedBufferRefStructKernel(NestedFixedBufferRefStruct holder, int[] o)
    {
        o[0] = holder.Inner.Values[1] + holder.Inner.Values[2] + holder.Count;
    }
}
