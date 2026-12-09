using System;
using System.Collections.Generic;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Runtime;

/// <summary>
/// <c>Math.BigMul</c> gives the full product on every path (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude,
/// CopySign, ILogB and Math.Sign of float and double have no device mapping)). The expected values are the .NET
/// methods called on the host with the same operands, over every pair of a list that holds the corners of the types
/// (<c>MinValue</c>, <c>MaxValue</c>, -1, 0, the 32-bit boundaries); a few results are also written out so that the
/// check does not rest on the oracle alone. The managed path runs the .NET methods themselves.
/// </summary>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public class MathBigMulTests : TranspilerTestBase
{
    private static readonly long[] s_signed =
    [
        0, 1, -1, 2, -3, 5, 7, -7, long.MinValue, long.MaxValue, long.MinValue + 1, 0x123456789ABCDEF0L,
        -0x123456789ABCDEF0L, int.MaxValue, (long)int.MinValue, 0x100000000L, 0xFFFFFFFFL, -0x100000000L,
    ];

    private static readonly int[] s_signed32 =
    [
        0, 1, -1, 2, -3, 5, int.MinValue, int.MaxValue, int.MinValue + 1, 65535, 65536, -65536, 46341,
    ];

    // Operand lists are all pairs of a list, laid out as two parallel arrays
    private static (T[] Left, T[] Right) AllPairs<T>(T[] values)
    {
        var left = new List<T>();
        var right = new List<T>();
        foreach (var a in values)
        {
            foreach (var b in values)
            {
                left.Add(a);
                right.Add(b);
            }
        }

        return (left.ToArray(), right.ToArray());
    }

    // mutant: __gsharp_bigmul_i64 with __umul64hi instead of __mul64hi (the high half of every negative operand is off)
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_Int64_GivesBothHalves(bool forceManaged)
    {
        long[] a = [-3, 5];
        long[] b = [5, -3];
        var high = new long[2];
        var low = new long[2];

        Run(forceManaged, () => MathBigMulKernels.LaunchBigMulInt64Kernel(a, b, high, low, blockDimX: 2));

        Assert.Equal([-1L, -1L], high);
        Assert.Equal([-15L, -15L], low);
    }

    // mutant: __gsharp_bigmul_i64 writing *low = 0 (the low half of (MinValue, -1) is MinValue)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_Int64MinValueOperands_GiveTheHighHalf(bool forceManaged)
    {
        long[] a = [long.MinValue, long.MinValue, long.MaxValue, -1];
        long[] b = [long.MinValue, -1, long.MinValue, -1];
        var high = new long[4];
        var low = new long[4];

        Run(forceManaged, () => MathBigMulKernels.LaunchBigMulInt64Kernel(a, b, high, low, blockDimX: 4));

        Assert.Equal([4611686018427387904L, 0L, -4611686018427387904L, 0L], high);
        Assert.Equal([0L, long.MinValue, long.MinValue, 1L], low);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_Int64AllPairs_MatchDotNet(bool forceManaged)
    {
        var (a, b) = AllPairs(s_signed);
        var high = new long[a.Length];
        var low = new long[a.Length];

        Run(forceManaged, () => MathBigMulKernels.LaunchBigMulInt64Kernel(a, b, high, low, blockDimX: (uint)a.Length));

        var mismatches = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            long expectedHigh = Math.BigMul(a[i], b[i], out long expectedLow);
            if (expectedHigh != high[i] || expectedLow != low[i])
            {
                mismatches.Add($"BigMul({a[i]}, {b[i]}): expected ({expectedHigh}, {expectedLow}), got ({high[i]}, {low[i]})");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    // mutant: __gsharp_bigmul_u64 with a high half of a * b >> 32
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_UInt64MaxValue_GivesTheHighHalf(bool forceManaged)
    {
        ulong[] a = [ulong.MaxValue, ulong.MaxValue, 1UL << 63];
        ulong[] b = [ulong.MaxValue, 1, 2];
        var high = new ulong[3];
        var low = new ulong[3];

        Run(forceManaged, () => MathBigMulKernels.LaunchBigMulUInt64Kernel(a, b, high, low, blockDimX: 3));

        Assert.Equal([ulong.MaxValue - 1, 0UL, 1UL], high);
        Assert.Equal([1UL, ulong.MaxValue, 0UL], low);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_UInt64AllPairs_MatchDotNet(bool forceManaged)
    {
        var (signedA, signedB) = AllPairs(s_signed);
        var a = Array.ConvertAll(signedA, static v => unchecked((ulong)v));
        var b = Array.ConvertAll(signedB, static v => unchecked((ulong)v));
        var high = new ulong[a.Length];
        var low = new ulong[a.Length];

        Run(forceManaged, () => MathBigMulKernels.LaunchBigMulUInt64Kernel(a, b, high, low, blockDimX: (uint)a.Length));

        var mismatches = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            ulong expectedHigh = Math.BigMul(a[i], b[i], out ulong expectedLow);
            if (expectedHigh != high[i] || expectedLow != low[i])
            {
                mismatches.Add($"BigMul({a[i]}, {b[i]}): expected ({expectedHigh}, {expectedLow}), got ({high[i]}, {low[i]})");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    // mutant: __gsharp_bigmul_i32 as (long long)(a * b) (the product wraps in 32 bits)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_Int32_DoesNotWrap(bool forceManaged)
    {
        int[] a = [int.MaxValue, int.MinValue, 65536];
        int[] b = [int.MaxValue, int.MinValue, 65536];
        var product = new long[3];
        var aliasProduct = new long[3];

        Run(forceManaged, () => MathBigMulKernels.LaunchBigMulInt32Kernel(a, b, product, aliasProduct, blockDimX: 3));

        Assert.Equal([4611686014132420609L, 4611686018427387904L, 4294967296L], product);
        Assert.Equal(product, aliasProduct);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_Int32AndUInt32AllPairs_MatchDotNet(bool forceManaged)
    {
        var (a, b) = AllPairs(s_signed32);
        var product = new long[a.Length];
        var aliasProduct = new long[a.Length];
        var (ua, ub) = (Array.ConvertAll(a, static v => unchecked((uint)v)), Array.ConvertAll(b, static v => unchecked((uint)v)));
        var uproduct = new ulong[a.Length];
        var ualiasProduct = new ulong[a.Length];

        Run(forceManaged, () =>
        {
            MathBigMulKernels.LaunchBigMulInt32Kernel(a, b, product, aliasProduct, blockDimX: (uint)a.Length);
            MathBigMulKernels.LaunchBigMulUInt32Kernel(ua, ub, uproduct, ualiasProduct, blockDimX: (uint)a.Length);
        });

        var mismatches = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            if (Math.BigMul(a[i], b[i]) != product[i] || int.BigMul(a[i], b[i]) != aliasProduct[i])
            {
                mismatches.Add($"BigMul({a[i]}, {b[i]}): expected {Math.BigMul(a[i], b[i])}, got {product[i]} / {aliasProduct[i]}");
            }

            if (Math.BigMul(ua[i], ub[i]) != uproduct[i] || uint.BigMul(ua[i], ub[i]) != ualiasProduct[i])
            {
                mismatches.Add($"BigMul({ua[i]}, {ub[i]}): expected {Math.BigMul(ua[i], ub[i])}, got {uproduct[i]} / {ualiasProduct[i]}");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void BigMul_NativeIntegers_MatchDotNet(bool forceManaged)
    {
        var (a, b) = AllPairs(s_signed);
        var ua = Array.ConvertAll(a, static v => unchecked((ulong)v));
        var ub = Array.ConvertAll(b, static v => unchecked((ulong)v));
        var high = new long[a.Length];
        var low = new long[a.Length];
        var uhigh = new ulong[a.Length];
        var ulow = new ulong[a.Length];

        Run(forceManaged, () =>
        {
            MathBigMulKernels.LaunchBigMulNativeIntKernel(a, b, high, low, blockDimX: (uint)a.Length);
            MathBigMulKernels.LaunchBigMulNativeUIntKernel(ua, ub, uhigh, ulow, blockDimX: (uint)a.Length);
        });

        var mismatches = new List<string>();
        for (int i = 0; i < a.Length; i++)
        {
            nint expectedHigh = nint.BigMul((nint)a[i], (nint)b[i], out nint expectedLow);
            if (expectedHigh != (nint)high[i] || expectedLow != (nint)low[i])
            {
                mismatches.Add($"nint.BigMul({a[i]}, {b[i]}): expected ({expectedHigh}, {expectedLow}), got ({high[i]}, {low[i]})");
            }

            nuint expectedUHigh = nuint.BigMul((nuint)ua[i], (nuint)ub[i], out nuint expectedULow);
            if (expectedUHigh != (nuint)uhigh[i] || expectedULow != (nuint)ulow[i])
            {
                mismatches.Add($"nuint.BigMul({ua[i]}, {ub[i]}): expected ({expectedUHigh}, {expectedULow}), got ({uhigh[i]}, {ulow[i]})");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    // The managed path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
