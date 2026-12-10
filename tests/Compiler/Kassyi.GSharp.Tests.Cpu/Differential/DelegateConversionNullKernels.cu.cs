#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Cpu.Differential;

/// <summary>
/// Kernels that call the delegate of a user-defined conversion, which is null: what the operator returns, whatever its
/// operand is (a struct made from a method group). CPU only: a struct constructor that takes a delegate does not build
/// for CUDA yet.
/// </summary>
public static partial class DelegateConversionNullKernels
{
    [GpuDeviceFunction]
    private static int Square(int x) => x * x;

    [GpuKernel]
    public static void NullExplicitConversionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = ((Func<int>)new NullDelegateSource(Square))();
    }

    [GpuKernel]
    public static void NullImplicitConversionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        Func<long> f = new NullDelegateSource(Square);
        dst[t] = (int)f();
    }
}

/// <summary>A struct whose conversions to a delegate type give null.</summary>
public struct NullDelegateSource
{
    public int Seed;

    public NullDelegateSource(Func<int, int> f)
    {
        Seed = f(2);
    }

    public static explicit operator Func<int>(NullDelegateSource source) => null;

    public static implicit operator Func<long>(NullDelegateSource source) => null;
}
