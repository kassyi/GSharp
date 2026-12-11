#nullable enable
using System;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for <c>MaxMagnitude</c>, <c>MinMagnitude</c>, <c>CopySign</c> and <c>ILogB</c> (#2124 (Math.DivRem,
/// BigMul, MaxMagnitude, MinMagnitude, CopySign, ILogB and Math.Sign of float and double have no device mapping)): every
/// pair of the corner values (both zeros, the infinities, NaNs with a payload, the subnormal limits, the extreme normal
/// values) gives the same bits on the managed path, the native CPU build and CUDA as in the .NET oracle.
/// </summary>
public sealed class MathMagnitudeDifferentialTests
{
    private static readonly double[] s_doubleCases =
    [
        0.0, -0.0, 1.0, -1.0, 2.0, -2.0, 3.0, -3.0, 0.5, double.PositiveInfinity, double.NegativeInfinity,
        BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_0000), BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8_0000_0000_0000)),
        BitConverter.Int64BitsToDouble(0x7FF0_0000_0000_0001), BitConverter.Int64BitsToDouble(0x7FF4_0000_0000_0000),
        BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8_0000_0000_0001)), double.Epsilon, -double.Epsilon,
        BitConverter.Int64BitsToDouble(0x000F_FFFF_FFFF_FFFF), double.MaxValue, double.MinValue, 2.2250738585072014E-308,
    ];

    private static readonly float[] s_singleCases =
    [
        0.0f, -0.0f, 1.0f, -1.0f, 2.0f, -2.0f, 3.0f, -3.0f, 0.5f, float.PositiveInfinity, float.NegativeInfinity,
        BitConverter.Int32BitsToSingle(0x7FC0_0000), BitConverter.Int32BitsToSingle(unchecked((int)0xFFC0_0000)),
        BitConverter.Int32BitsToSingle(0x7F80_0001), BitConverter.Int32BitsToSingle(0x7FA0_0000),
        BitConverter.Int32BitsToSingle(unchecked((int)0xFFC0_0001)), float.Epsilon, -float.Epsilon,
        BitConverter.Int32BitsToSingle(0x007F_FFFF), float.MaxValue, float.MinValue, 1.17549435E-38f,
    ];

    // Every pair of the corner values: 22 * 22 = 484 rows
    private const int Rows = 484;

    internal static readonly DifferentialCase s_doubleMagnitude = DiffCases.CreateRows<double, double, double>(
        MathMagnitudeDifferentialKernels.LaunchDoubleMagnitudeKernel,
        inputs: static (_, rows) => new DiffBuffers()
            .In("a", Pairs(s_doubleCases, rows, first: true))
            .In("b", Pairs(s_doubleCases, rows, first: false))
            .Out<double>("dst", rows, ["max_magnitude", "min_magnitude", "copy_sign"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        firstInputName: "a",
        secondInputName: "b");

    internal static readonly DifferentialCase s_singleMagnitude = DiffCases.CreateRows<float, float, float>(
        MathMagnitudeDifferentialKernels.LaunchSingleMagnitudeKernel,
        inputs: static (_, rows) => new DiffBuffers()
            .In("a", Pairs(s_singleCases, rows, first: true))
            .In("b", Pairs(s_singleCases, rows, first: false))
            .Out<float>("dst", rows, ["max_magnitude", "min_magnitude", "copy_sign"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        firstInputName: "a",
        secondInputName: "b");

    internal static readonly DifferentialCase s_ilogb = DiffCases.CreateRows<double, float, int>(
        MathMagnitudeDifferentialKernels.LaunchILogBKernel,
        inputs: static (_, rows) => new DiffBuffers()
            .In("d", Pairs(s_doubleCases, rows, first: true))
            .In("f", Pairs(s_singleCases, rows, first: true))
            .Out<int>("dst", rows, ["double_ilogb", "single_ilogb"], OutputPolicy.Bitwise),
        shapes: LaunchShapes.OneDimensionalMatrix(Rows),
        firstInputName: "d",
        secondInputName: "f");

    // mutant: signbit(x) ? y : x replaced by x in __gsharp_max_magnitude_f64
    // input: the pair (-2, 2) and (-0, +0) of the corner values
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Magnitude_DoublePairs_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_doubleMagnitude);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Magnitude_SinglePairs_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_singleMagnitude);

    // mutant: -1011 replaced by -1010 in __gsharp_ilogb_f64
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void ILogB_CornerValues_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_ilogb);

    // The row r of the matrix of all pairs: the first operand cycles fast, the second slowly
    private static T[] Pairs<T>(T[] cases, int rows, bool first)
    {
        var values = new T[rows];
        for (int i = 0; i < rows; i++)
        {
            values[i] = first ? cases[i % cases.Length] : cases[i / cases.Length % cases.Length];
        }

        return values;
    }
}
