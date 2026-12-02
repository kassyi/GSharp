using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.TestCases.Marshaling;

public struct AliasLeaf
{
    public int[] Items;
}

public struct AliasMiddle
{
    public AliasLeaf Inner;
    public Memory<float> View;
}

public struct AliasScalars
{
    public int A;
    public float B;
}

public struct AliasReadOnlyHolder
{
    public ReadOnlyMemory<int> Window;
    public int Tag;
}

public struct AliasSelfHolder
{
    public AliasSelfHolder[] Children;
    public int Tag;
}

public static unsafe class AliasKernels
{
    [GpuKernel]
    public static void RefOfOtherType(in int q, ref float p)
    {
    }

    [GpuKernel]
    public static void OutOfOtherType(in int q, out double p)
    {
        p = 0;
    }

    [GpuKernel]
    public static void WritableSpan(in int q, Span<float> p)
    {
    }

    [GpuKernel]
    public static void ReadOnlySpanOnly(in int q, ReadOnlySpan<float> p)
    {
    }

    [GpuKernel]
    public static void ReadOnlyArrayOnly(in int q, [GpuReadOnly] float[] p)
    {
    }

    [GpuKernel]
    public static void ScalarStructByValue(in int q, AliasScalars p)
    {
    }

    [GpuKernel]
    public static void ArrayStructByValue(in int q, AliasLeaf p)
    {
    }

    [GpuKernel]
    public static void ArrayStructByIn(in int q, in AliasLeaf p)
    {
    }

    [GpuKernel]
    public static void ArrayStructTwoDeep(in long q, AliasMiddle p)
    {
    }

    [GpuKernel]
    public static void ReadOnlyViewField(in int q, AliasReadOnlyHolder p)
    {
    }

    [GpuKernel]
    public static void OnlyScalarIns(in int q, in int r)
    {
    }

    [GpuKernel]
    public static void PointerParameter(in int q, float* p)
    {
    }

    [GpuKernel]
    public static void SelfHoldingStruct(in int q, AliasSelfHolder p)
    {
    }

    [GpuKernel]
    public static void NoOtherParameter(in int q)
    {
    }

    [GpuKernel]
    public static void ByValueScalarBeside(int q, ref int p)
    {
    }

    [GpuKernel]
    public static void RefReadOnlyBesideRef(ref readonly int q, ref float p)
    {
    }
}
