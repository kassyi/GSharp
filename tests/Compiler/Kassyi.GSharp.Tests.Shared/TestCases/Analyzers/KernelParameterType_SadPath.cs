using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Analyzers;

public sealed class KernelParameterBag
{
    public int Count;
}

public interface IKernelParameterShape
{
}

public delegate int KernelParameterTransform(int x);

public struct KernelParameterPoint
{
    public int X;
}

public static partial class KernelParameterTypeCases
{
    [GpuKernel]
    public static void ClassParameter(KernelParameterBag bag, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void InterfaceParameter(IKernelParameterShape shape, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void DelegateParameter(KernelParameterTransform transform, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void ObjectByReference(ref object value, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void ExtensionReceiver(this KernelParameterBag bag, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void StringParameter(string text, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void ArrayOfClass(KernelParameterBag[] bags, int[] o) { o[0] = 42; }

    [GpuKernel]
    public static void TupleWithReference((string, int) pair, int[] o) { o[0] = pair.Item2; }

    [GpuKernel]
    public static void NullableMemoryOfReferences(Memory<string>? texts, int[] o) { o[0] = 42; }

    // Arrays, spans, values, structs and tuples of values have a device representation: no GSH0112
    [GpuKernel]
    public static void DeviceParameters(int[] o, Span<float> s, KernelParameterPoint p, KernelParameterPoint[] ps,
        ref int r)
    {
        o[0] = p.X + ps[0].X + r + (int)s[0];
    }

    [GpuKernel]
    public static void ValueTupleParameter((int, float) pair, int[] o) { o[0] = pair.Item1; }

    // An array of arrays: the launcher would pass the outer array of 8-byte managed references as views of rows
    [GpuKernel]
    public static void JaggedArray(int[][] rows, int[] o) { o[0] = rows[0][0]; }

    [GpuKernel]
    public static void SpanOfArrays(Span<int[]> rows, int[] o) { o[0] = rows[0][0]; }

    [GpuKernel]
    public static void TupleWithJaggedArray((int[][], int) pair, int[] o) { o[0] = pair.Item2; }

    // A ref struct that holds an array has no fields the launcher can copy, a StackLinq query included
    [GpuKernel]
    public static void QueryParameter(Kassyi.ZeroAlloc.Linq.StackEnumerable<Kassyi.ZeroAlloc.Linq.ArrayEnumerator<int>, int> query, int[] o)
    {
        o[0] = Kassyi.ZeroAlloc.Linq.StackLinqExtensions.Sum(query);
    }

    [GpuKernel]
    public static void RefStructWithArray(KernelParameterArrayHolder holder, int[] o) { o[0] = holder.Values[0]; }

    [GpuKernel]
    public static void RefStructOfValues(KernelParameterValueHolder holder, int[] o) { o[0] = holder.Count; }

    // An array, span or immutable array of tuples that hold an array, and a ref struct whose tuple field holds one
    [GpuKernel]
    public static void ArrayOfTuplesWithArray((int[], int)[] rows, int[] o) { o[0] = rows[0].Item2; }

    [GpuKernel]
    public static void ImmutableArrayOfArrays(System.Collections.Immutable.ImmutableArray<int[]> rows, int[] o) { o[0] = rows[0][0]; }

    [GpuKernel]
    public static void RefStructWithTuple(KernelParameterTupleHolder holder, int[] o) { o[0] = holder.Pair.Item2; }

    // A reference type inside the rows is reported as it is for one row: a string is GSH0112, dynamic is GSH0003
    [GpuKernel]
    public static void StringJaggedArray(string[][] rows, int[] o) { o[0] = 1; }

    [GpuKernel]
    public static void DynamicJaggedArray(dynamic[][] rows, int[] o) { o[0] = 1; }

    [GpuKernel]
    public static void DynamicArray(dynamic[] rows, int[] o) { o[0] = 1; }

    // A ref struct holds a reference through any field kind: a ref field, a pointer, a class and a struct nested deeper
    // than the check follows
    [GpuKernel]
    public static void RefStructWithRefField(KernelParameterRefFieldHolder holder, int[] o) { o[0] = holder.Slot; }

    [GpuKernel]
    public static unsafe void RefStructWithPointer(KernelParameterPointerHolder holder, int[] o) { o[0] = *holder.Pointer; }

    [GpuKernel]
    public static void RefStructWithClass(KernelParameterClassHolder holder, int[] o) { o[0] = holder.Bag.Count; }

    [GpuKernel]
    public static void RefStructWithDeepStruct(KernelParameterDeepHolder holder, int[] o) { o[0] = holder.Chain.Next.Next.Next.Next.Next.Next.Next.Next.Next.Values[0]; }

    // Rows inside a tuple of plain values, and an array of structs with a jagged field
    [GpuKernel]
    public static void ArrayOfTupleArrays((int, int)[][] rows, int[] o) { o[0] = rows[0][0].Item1; }

    [GpuKernel]
    public static void SpanOfTupleArrays(System.Span<(int, int)[]> rows, int[] o) { o[0] = rows[0][0].Item1; }

    [GpuKernel]
    public static void ArrayOfStructsWithJaggedField(KernelParameterJaggedFieldHolder[] holders, int[] o) { o[0] = holders[0].Rows[0][0]; }

    // Nested value structs are accepted
    [GpuKernel]
    public static void RefStructWithTwoLevels(KernelParameterTwoLevelHolder holder, int[] o) { o[0] = holder.Outer.Inner.Value; }

    // A generic kernel has no launcher, so a type argument such as int[] is never launched
    [GpuKernel]
    public static void GenericArray<T>(T[] values, int[] o) { o[0] = values.Length; }

    // A chain of value structs has no cycle and no reference however deep it is, so it launches
    [GpuKernel]
    public static void RefStructWithDeepValues(KernelParameterDeepValueHolder holder, int[] o) { o[0] = holder.Chain.Next.Next.Next.Next.Next.Next.Next.Next.Next.Value; }

    // [In] does not help: the launcher pins the outer array of rows for a launched struct as for a parameter
    [GpuKernel]
    public static void InArrayOfStructsWithJaggedField([System.Runtime.InteropServices.In] KernelParameterJaggedFieldHolder[] holders, int[] o) { o[0] = holders[0].Rows[0][0]; }

    [GpuKernel]
    public static void InArrayOfStructsWithRowsOfStructs([System.Runtime.InteropServices.In] KernelParameterRowsOfStructsHolder[] holders, int[] o) { o[0] = holders[0].Nested[0][0].Data[0]; }

    // A fixed buffer is inline storage, not a reference: its field type is a pointer, but the launcher copies it
    [GpuKernel]
    public static unsafe void RefStructWithFixedBuffer(KernelParameterFixedBufferHolder holder, int[] o) { o[0] = holder.Values[0] + holder.Count; }

    [GpuKernel]
    public static unsafe void RefStructWithNestedFixedBuffer(KernelParameterNestedFixedBufferHolder holder, int[] o) { o[0] = holder.Inner.Values[0]; }

    // A pointer next to a fixed buffer in a struct nested in the ref struct is still a host address
    [GpuKernel]
    public static unsafe void RefStructWithNestedPointer(KernelParameterNestedPointerHolder holder, int[] o) { o[0] = holder.Inner.Values[0] + *holder.Inner.Pointer; }
}

public ref struct KernelParameterArrayHolder
{
    public int[] Values;
}

public ref struct KernelParameterValueHolder
{
    public int Count;
}

public ref struct KernelParameterTupleHolder
{
    public (int[], int) Pair;
}

public ref struct KernelParameterRefFieldHolder
{
    public ref int Slot;
}

public unsafe ref struct KernelParameterPointerHolder
{
    public int* Pointer;
}

public ref struct KernelParameterClassHolder
{
    public KernelParameterBag Bag;
}

public ref struct KernelParameterDeepHolder
{
    public KernelParameterChain0 Chain;
}

public struct KernelParameterChain0 { public KernelParameterChain1 Next; }
public struct KernelParameterChain1 { public KernelParameterChain2 Next; }
public struct KernelParameterChain2 { public KernelParameterChain3 Next; }
public struct KernelParameterChain3 { public KernelParameterChain4 Next; }
public struct KernelParameterChain4 { public KernelParameterChain5 Next; }
public struct KernelParameterChain5 { public KernelParameterChain6 Next; }
public struct KernelParameterChain6 { public KernelParameterChain7 Next; }
public struct KernelParameterChain7 { public KernelParameterChain8 Next; }
public struct KernelParameterChain8 { public KernelParameterChain9 Next; }
public struct KernelParameterChain9 { public int[] Values; }

public struct KernelParameterJaggedFieldHolder { public int[][] Rows; }

public struct KernelParameterRowsOfStructsHolder { public KernelParameterArrayStruct[][] Nested; }
public struct KernelParameterArrayStruct { public int[] Data; }

public struct KernelParameterTwoLevelInner { public int Value; }
public struct KernelParameterTwoLevelOuter { public KernelParameterTwoLevelInner Inner; }
public ref struct KernelParameterTwoLevelHolder { public KernelParameterTwoLevelOuter Outer; }

public ref struct KernelParameterDeepValueHolder { public KernelParameterValueChain0 Chain; }
public struct KernelParameterValueChain0 { public KernelParameterValueChain1 Next; }
public struct KernelParameterValueChain1 { public KernelParameterValueChain2 Next; }
public struct KernelParameterValueChain2 { public KernelParameterValueChain3 Next; }
public struct KernelParameterValueChain3 { public KernelParameterValueChain4 Next; }
public struct KernelParameterValueChain4 { public KernelParameterValueChain5 Next; }
public struct KernelParameterValueChain5 { public KernelParameterValueChain6 Next; }
public struct KernelParameterValueChain6 { public KernelParameterValueChain7 Next; }
public struct KernelParameterValueChain7 { public KernelParameterValueChain8 Next; }
public struct KernelParameterValueChain8 { public KernelParameterValueChain9 Next; }
public struct KernelParameterValueChain9 { public int Value; }

public unsafe ref struct KernelParameterFixedBufferHolder
{
    public fixed int Values[4];
    public int Count;
}

public unsafe struct KernelParameterFixedBufferInner { public fixed int Values[4]; }

public ref struct KernelParameterNestedFixedBufferHolder { public KernelParameterFixedBufferInner Inner; }

public unsafe struct KernelParameterPointerInner
{
    public fixed int Values[4];
    public int* Pointer;
}

public ref struct KernelParameterNestedPointerHolder { public KernelParameterPointerInner Inner; }
