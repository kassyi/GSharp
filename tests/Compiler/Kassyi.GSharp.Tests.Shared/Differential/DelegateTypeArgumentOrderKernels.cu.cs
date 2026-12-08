#nullable disable
using System;
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A struct that a delegate returns.</summary>
public struct DelegatePair
{
    public int A;
    public int B;
}

/// <summary>A delegate type of its own whose result is wider than its argument.</summary>
public delegate long DelegateWideOp(int x);

/// <summary>Kernels whose delegates have a result type that differs from the argument type, in a kernel and in a device function.</summary>
[SkipSnapshotConsistency("One class in five files: the kernels use device functions of the other files, so no file compiles alone")]
public static partial class DelegateEmissionDifferentialKernels
{
    // The argument of the delegates: 16 bits of the input, so that the products below stay inside a long
    [GpuDeviceFunction]
    private static int Narrow(int value) => (value & 0xFFFF) - 32768;

    // Func<A, R> with A different from R: the result keeps its type, the argument keeps its type
    [GpuKernel]
    public static void TypeArgumentOrderKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        int v = Narrow(a[t]);
        Func<int, long> wide = x => (long)x * 3000000000L;
        Func<int, int, long> wideTwo = (x, y) => (long)x * y * 1000000000L;
        Func<long, int> narrow = x => (int)(x >> 32);
        Func<float, int> scaled = x => (int)(x * 2.5f);
        Func<int, bool> positive = x => x > 0;
        Func<int, DelegatePair> make = x => new DelegatePair { A = x, B = -x };
        DelegateWideOp own = x => (long)x * 5000000000L;
        long total = 0;
        Action<long, int> accumulate = (x, k) => total += x * k;
        accumulate(5000000000L, 2);

        int col = t * 8;
        dst[col + 0] = (int)(wide(v) / 1000000000L);
        dst[col + 1] = (int)(wideTwo(v, 3) / 1000000000L);
        dst[col + 2] = narrow(((long)v << 32) | 5L);
        dst[col + 3] = scaled(v / 4f);
        dst[col + 4] = positive(v) ? 1 : 0;
        DelegatePair pair = make(v);
        dst[col + 5] = pair.A * 7 + pair.B;
        dst[col + 6] = (int)(own(v) / 1000000000L);
        dst[col + 7] = (int)(total / 1000000000L);
    }

    // The same delegates in a device function
    [GpuDeviceFunction]
    private static int TypeArgumentOrderDeviceFunction(int v)
    {
        Func<int, long> wide = x => (long)x * 3000000000L;
        Func<int, DelegatePair> make = x => new DelegatePair { A = x, B = -x };
        DelegatePair pair = make(v);
        return (int)(wide(v) / 1000000000L) + pair.B;
    }

    [GpuKernel]
    public static void TypeArgumentOrderDeviceFunctionKernel(int[] a, int[] dst, int n)
    {
        int t = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (t >= n)
        {
            return;
        }

        dst[t] = TypeArgumentOrderDeviceFunction(Narrow(a[t]));
    }
}
