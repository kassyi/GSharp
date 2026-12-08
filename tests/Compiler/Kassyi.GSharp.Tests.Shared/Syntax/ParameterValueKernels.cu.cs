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
}
