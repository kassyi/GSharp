using System;
using System.Collections.Generic;
using Kassyi.GSharp.Runtime;
using Kassyi.GSharp.Runtime.Aot;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Syntax;

/// <summary>
/// <c>MaxMagnitude</c>, <c>MinMagnitude</c>, <c>CopySign</c> and <c>ILogB</c> give the .NET values bit for bit on every
/// path (#2124 (Math.DivRem, BigMul, MaxMagnitude, MinMagnitude, CopySign, ILogB and Math.Sign of float and double have
/// no device mapping)). The expected values are the .NET methods called on the host over every pair of a list of the
/// corners: both zeros, the infinities, quiet and signaling NaNs with and without a payload, the subnormal limits and
/// the extreme normal values. Every result is compared bit for bit, so a zero keeps its sign. The exception is a pair
/// with a NaN given to <c>MaxMagnitude</c> or <c>MinMagnitude</c>: the documentation of both methods says only that a
/// NaN comes back, not which payload or sign (the .NET runtime of Linux returns the second of two NaNs, the Prelude the
/// first, and .NET 11 quiets a signaling NaN while the Prelude returns it unchanged), so such a pair is expected to give
/// a NaN, and no particular payload or sign. <c>CopySign</c> is compared in full.
/// </summary>
[Category(TestCategory.Syntax)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.GlobalStateSequential)]
public class MathMagnitudeTests : TranspilerTestBase
{
    // The first operations of s_operations, MaxMagnitude and MinMagnitude with the generic forms; CopySign follows
    private const int MagnitudeOperationCount = 4;

    private static readonly double[] s_doubles =
    [
        0.0, -0.0, 1.0, -1.0, 2.0, -2.0, 3.0, -3.0, 0.5, double.PositiveInfinity, double.NegativeInfinity,
        BitConverter.Int64BitsToDouble(0x7FF8000000000000L), BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000000UL)),
        BitConverter.Int64BitsToDouble(0x7FF0000000000001L), BitConverter.Int64BitsToDouble(0x7FF4000000000000L),
        BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000001UL)), BitConverter.Int64BitsToDouble(0x7FF800000000ABCDL),
        double.Epsilon, -double.Epsilon, BitConverter.Int64BitsToDouble(0x000FFFFFFFFFFFFFL),
        BitConverter.Int64BitsToDouble(unchecked((long)0x800FFFFFFFFFFFFFUL)), double.MaxValue, double.MinValue,
        2.2250738585072014E-308,
    ];

    private static readonly float[] s_singles =
    [
        0.0f, -0.0f, 1.0f, -1.0f, 2.0f, -2.0f, 3.0f, -3.0f, 0.5f, float.PositiveInfinity, float.NegativeInfinity,
        BitConverter.Int32BitsToSingle(0x7FC00000), BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00000)),
        BitConverter.Int32BitsToSingle(0x7F800001), BitConverter.Int32BitsToSingle(0x7FA00000),
        BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00001)), BitConverter.Int32BitsToSingle(0x7FC0ABCD),
        float.Epsilon, -float.Epsilon, BitConverter.Int32BitsToSingle(0x007FFFFF),
        BitConverter.Int32BitsToSingle(unchecked((int)0x807FFFFF)), float.MaxValue, float.MinValue, 1.17549435E-38f,
    ];

    private static readonly string[] s_operations =
        ["MaxMagnitude", "MinMagnitude", "generic MaxMagnitude", "generic MinMagnitude", "CopySign", "generic CopySign"];

    // mutant: signbit(x) ? y : x replaced by x in __gsharp_max_magnitude_f64 (-2 and 2 give -2, -0 and +0 give -0)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void MaxMagnitude_EqualMagnitudes_PicksThePositive(bool forceManaged)
    {
        double[] left = [-2.0, 2.0, -0.0, 0.0];
        double[] right = [2.0, -2.0, 0.0, -0.0];
        var result = new double[left.Length * 6];

        Run(forceManaged, () => MathMagnitudeKernels.LaunchDoubleMagnitudeKernel(left, right, result,
            blockDimX: (uint)left.Length));

        Assert.Equal([2.0, 2.0, 0.0, 0.0], [result[0], result[6], result[12], result[18]]);
        Assert.Equal([BitConverter.DoubleToInt64Bits(2.0), BitConverter.DoubleToInt64Bits(2.0), 0L, 0L],
            [BitConverter.DoubleToInt64Bits(result[0]), BitConverter.DoubleToInt64Bits(result[6]),
             BitConverter.DoubleToInt64Bits(result[12]), BitConverter.DoubleToInt64Bits(result[18])]);
        // MinMagnitude is the mirror: the negative one of two equal magnitudes
        Assert.Equal([-2.0, -2.0], [result[1], result[7]]);
        Assert.Equal([BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(-0.0)],
            [BitConverter.DoubleToInt64Bits(result[13]), BitConverter.DoubleToInt64Bits(result[19])]);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Magnitude_DoubleAllPairs_MatchDotNetBitForBit(bool forceManaged)
    {
        var (left, right) = AllPairs(s_doubles);
        var result = new double[left.Length * 6];

        Run(forceManaged, () => MathMagnitudeKernels.LaunchDoubleMagnitudeKernel(left, right, result,
            blockDimX: (uint)left.Length));

        var mismatches = new List<string>();
        for (int i = 0; i < left.Length; i++)
        {
            double x = left[i];
            double y = right[i];
            double[] expected =
            [
                Math.MaxMagnitude(x, y), Math.MinMagnitude(x, y), double.MaxMagnitude(x, y), double.MinMagnitude(x, y),
                Math.CopySign(x, y), double.CopySign(x, y),
            ];
            for (int k = 0; k < expected.Length; k++)
            {
                // Which NaN MaxMagnitude and MinMagnitude return for a NaN operand is not defined (runtimes differ in
                // the payload and in quieting), so only that the result is a NaN is expected; CopySign copies the sign
                // bit of y and is compared in full
                if (k < MagnitudeOperationCount && (double.IsNaN(x) || double.IsNaN(y)))
                {
                    if (!double.IsNaN(result[i * 6 + k]))
                    {
                        mismatches.Add($"{s_operations[k]}({Show(x)}, {Show(y)}): expected a NaN, got {result[i * 6 + k]}");
                    }

                    continue;
                }

                long expectedBits = BitConverter.DoubleToInt64Bits(expected[k]);
                long actualBits = BitConverter.DoubleToInt64Bits(result[i * 6 + k]);
                if (expectedBits != actualBits)
                {
                    mismatches.Add($"{s_operations[k]}({Show(x)}, {Show(y)}): expected {expectedBits:X16}, got {actualBits:X16}");
                }
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Magnitude_SingleAllPairs_MatchDotNetBitForBit(bool forceManaged)
    {
        var (left, right) = AllPairs(s_singles);
        var result = new float[left.Length * 6];

        Run(forceManaged, () => MathMagnitudeKernels.LaunchSingleMagnitudeKernel(left, right, result,
            blockDimX: (uint)left.Length));

        var mismatches = new List<string>();
        for (int i = 0; i < left.Length; i++)
        {
            float x = left[i];
            float y = right[i];
            float[] expected =
            [
                MathF.MaxMagnitude(x, y), MathF.MinMagnitude(x, y), float.MaxMagnitude(x, y), float.MinMagnitude(x, y),
                MathF.CopySign(x, y), float.CopySign(x, y),
            ];
            for (int k = 0; k < expected.Length; k++)
            {
                if (k < MagnitudeOperationCount && (float.IsNaN(x) || float.IsNaN(y)))
                {
                    if (!float.IsNaN(result[i * 6 + k]))
                    {
                        mismatches.Add($"{s_operations[k]}({Show(x)}, {Show(y)}): expected a NaN, got {result[i * 6 + k]}");
                    }

                    continue;
                }

                int expectedBits = BitConverter.SingleToInt32Bits(expected[k]);
                int actualBits = BitConverter.SingleToInt32Bits(result[i * 6 + k]);
                if (expectedBits != actualBits)
                {
                    mismatches.Add($"{s_operations[k]}({Show(x)}, {Show(y)}): expected {expectedBits:X8}, got {actualBits:X8}");
                }
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    // mutant: the mask 0x7FFFFFFFFFFFFFFF of __gsharp_copysign_f64 as 0x7FEFFFFFFFFFFFFF (the exponent loses a bit)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CopySign_NaNAndZero_CopiesOnlyTheSignBit(bool forceManaged)
    {
        double payloadNaN = BitConverter.Int64BitsToDouble(0x7FF800000000ABCDL);
        double[] left = [payloadNaN, 0.0, 5.0];
        double[] right = [-1.0, -0.0, double.NaN];
        var result = new double[left.Length * 6];

        Run(forceManaged, () => MathMagnitudeKernels.LaunchDoubleMagnitudeKernel(left, right, result,
            blockDimX: (uint)left.Length));

        Assert.Equal(0xFFF800000000ABCDUL, unchecked((ulong)BitConverter.DoubleToInt64Bits(result[4])));
        Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(result[10]));
        // The sign of the default NaN is set on x64 .NET (0xFFF8000000000000), and CopySign copies it as any sign bit
        Assert.Equal(double.IsNegative(double.NaN), double.IsNegative(result[16]));
    }

    // mutant: 0x7FFFFFFF of __gsharp_ilogb_f64 as 0x80000000 (the value of ilogb of CUDA); -1011 as -1010
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ILogB_EdgeValues_MatchDotNet(bool forceManaged)
    {
        var doubles = s_doubles;
        var singles = s_singles;
        var doubleResult = new int[doubles.Length * 2];
        var singleResult = new int[singles.Length * 2];

        Run(forceManaged, () =>
        {
            MathMagnitudeKernels.LaunchDoubleILogBKernel(doubles, doubleResult, blockDimX: (uint)doubles.Length);
            MathMagnitudeKernels.LaunchSingleILogBKernel(singles, singleResult, blockDimX: (uint)singles.Length);
        });

        var mismatches = new List<string>();
        for (int i = 0; i < doubles.Length; i++)
        {
            int expected = Math.ILogB(doubles[i]);
            if (doubleResult[i * 2] != expected || doubleResult[i * 2 + 1] != double.ILogB(doubles[i]))
            {
                mismatches.Add($"ILogB({Show(doubles[i])}): expected {expected}, got {doubleResult[i * 2]} / {doubleResult[i * 2 + 1]}");
            }
        }

        for (int i = 0; i < singles.Length; i++)
        {
            int expected = MathF.ILogB(singles[i]);
            if (singleResult[i * 2] != expected || singleResult[i * 2 + 1] != float.ILogB(singles[i]))
            {
                mismatches.Add($"ILogB({Show(singles[i])}): expected {expected}, got {singleResult[i * 2]} / {singleResult[i * 2 + 1]}");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));

        // The values the .NET documentation and the bit layout fix, so that the oracle is not the only witness
        Assert.Equal(int.MinValue, doubleResult[0]);
        Assert.Equal(int.MaxValue, doubleResult[11 * 2]);
        Assert.Equal(-1074, doubleResult[17 * 2]);
        Assert.Equal(-1023, doubleResult[19 * 2]);
        Assert.Equal(1023, doubleResult[21 * 2]);
        Assert.Equal(-149, singleResult[17 * 2]);
    }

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

    // Keeps the sign of zero and the bits of a NaN visible in failure messages
    private static string Show(double value) =>
        double.IsNaN(value) ? $"NaN:{BitConverter.DoubleToInt64Bits(value):X16}" :
        value == 0 && double.IsNegative(value) ? "-0" : value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static string Show(float value) =>
        float.IsNaN(value) ? $"NaN:{BitConverter.SingleToInt32Bits(value):X8}" :
        value == 0 && float.IsNegative(value) ? "-0" : value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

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
