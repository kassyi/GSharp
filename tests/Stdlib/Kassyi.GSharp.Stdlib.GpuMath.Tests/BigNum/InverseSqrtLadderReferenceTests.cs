#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The BigInteger run of the ladder of the inverse square root: it reproduces the reference model level by level, and
/// it keeps every property the derivation proves for operands at the edges of the range and for every first
/// <c>Y</c> the seed contract allows.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class InverseSqrtLadderReferenceTests
{
    /// <summary>
    /// The operand words <c>h</c> from 1 to 32 with the margins of the reference model: 0, 2 and
    /// <c>ceil((h - 1) / 2)</c>.
    /// </summary>
    public static TheoryData<int, int> SmallShapes()
    {
        var data = new TheoryData<int, int>();
        for (var h = 1; h <= 32; h++)
        {
            foreach (var m in new[] { 0, 2, h / 2, (h + 1) / 2 }.Distinct())
            {
                data.Add(h, m);
            }
        }

        return data;
    }

    // Every level of the golden cases, from the table row alone: the words, Y, D and the result x agree with the
    // reference model of the derivation. The cases hold the best and the worst first Y.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:CreateLevel `DShiftBits: 32 * a + 28` -> `DShiftBits: 32 * a + 29`
    // input: every case
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(InverseSqrtLadderReference.GoldenCases), MemberType = typeof(InverseSqrtLadderReference))]
    public void Run_GoldenCase_MatchesTheReferenceModel(int index, string label)
    {
        var golden = InverseSqrtLadderReference.Golden[index];
        var schedule = InverseSqrtLadderSchedule.Build(golden.OperandWords, golden.MarginWords);

        var trace = InverseSqrtLadderReference.Run(golden.Operand, schedule, golden.Seed);

        Assert.Equal(golden.OutShift, schedule.OutShift);
        Assert.Equal(golden.Levels.Count, trace.Levels.Count);
        for (var k = 0; k < trace.Levels.Count; k++)
        {
            var expected = golden.Levels[k];
            var actual = trace.Levels[k];
            Assert.True(
                expected.Words == actual.Row.P && expected.Y == actual.Y && expected.D == actual.D,
                $"{label} h={golden.OperandWords} m={golden.MarginWords}: level {k} (p = {actual.Row.P}) differs");
        }

        Assert.Equal(golden.X, trace.X);
    }

    // The eight properties of the derivation on every operand of the reference model (the power of four, its
    // neighbours, ones, patterns, near squares, random values) and on every first Y the seed contract allows: the
    // entry and exit bounds Y <= Y*(p) and Y < Y*(p) of every level, R >= 0, D < 2^(32 dw - 22), the cyclic product,
    // the error of the level, the guard bits and 0 <= floor(2^B / sqrt(X)) - x <= 1.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `p = p / 2 + 1` -> `p = (p + 1) / 2`
    // input: any shape with an even level above 2 words; D no longer fits its words
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:CreateLevel `SFirstWord: 2 * q - p - 1` -> `SFirstWord: p >= 4 && p % 2 == 0 ? 0 : 2 * q - p - 1`
    // input: any shape with an even level above 2 words
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(SmallShapes))]
    public void Run_OperandsAndSeedsOfTheModel_KeepEveryProperty(int operandWords, int marginWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(2133 + 37 * operandWords + marginWords);

        foreach (var (name, operand) in InverseSqrtLadderReference.Operands(operandWords, random))
        {
            foreach (var (seedName, seed) in InverseSqrtLadderReference.Seeds(operand, operandWords))
            {
                var trace = InverseSqrtLadderReference.Run(operand, schedule, seed);

                InverseSqrtLadderReference.AssertTraceProperties(operand, operandWords, marginWords, seed, trace,
                    $"h={operandWords} m={marginWords} {name} seed={seedName}");
            }
        }
    }

    // Y* is an integer for the power of four 2^(32h - 2), and a first Y equal to Y*(2) is allowed (the seed contract
    // is 0 <= Y*(2) - Y0). Then every level starts at Y* with R = 0 and D = 0, and only the guard -1 of the update
    // keeps the exit strictly below Y*. Without it the exit Y < Y*(p) fails at the first level.
    // Removing the `- 1` from the update in InverseSqrtLadderReference.Run (`y = entry + dy - 1`) makes this fail.
    // input: operand 2^(32h - 2) with the first Y = Y*(2) exactly
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(8, 4)]
    [InlineData(32, 16)]
    public void Run_PowerOfFourWithTheExactFirstY_StaysStrictlyBelowTheTarget(int operandWords, int marginWords)
    {
        var operand = BigInteger.One << (32 * operandWords - 2);
        var seed = InverseSqrtLadderReference.SeedTarget(operand, operandWords);
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);

        var trace = InverseSqrtLadderReference.Run(operand, schedule, seed);

        // Y*(2) = 2^63 exactly, and the first level sees a zero residual
        Assert.Equal(BigInteger.One << 63, seed);
        Assert.Equal(BigInteger.Zero, trace.Levels[0].D);
        InverseSqrtLadderReference.AssertTraceProperties(operand, operandWords, marginWords, seed, trace,
            $"h={operandWords} m={marginWords} power of four");
    }

    // The ladder stays correct for operands far wider than the model's: 100 and 1000 words, with the exact first Y,
    // the end of the contract and a random value.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:CreateLevel `AFirstWord: operandWords - a` -> `AFirstWord: operandWords - a + 1`
    // input: h = 100 and h = 1000 (A_k is the top p + 1 words, then X itself)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(100, 50)]
    [InlineData(100, 2)]
    [InlineData(1000, 500)]
    public void Run_WideOperand_KeepsEveryProperty(int operandWords, int marginWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(4211 + operandWords);
        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        (string Name, BigInteger Value)[] operands =
        [
            ("power of four", low),
            ("all ones", high - 1),
            ("top bit - 1", (high >> 1) - 1),
            ("random", InverseSqrtLadderReference.RandomBelow(random, low, high)),
        ];

        foreach (var (name, operand) in operands)
        {
            foreach (var (seedName, seed) in InverseSqrtLadderReference.Seeds(operand, operandWords))
            {
                var trace = InverseSqrtLadderReference.Run(operand, schedule, seed);

                InverseSqrtLadderReference.AssertTraceProperties(operand, operandWords, marginWords, seed, trace,
                    $"h={operandWords} m={marginWords} {name} seed={seedName}");
            }
        }
    }

    // A level whose first Y is above the target would break R >= 0; the check that guards the seed contract reports
    // it. One above Y*(2) of the power of four, h = 2.
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void AssertTraceProperties_SeedAboveTheTarget_Fails()
    {
        var operand = BigInteger.One << 62;
        var seed = InverseSqrtLadderReference.SeedTarget(operand, 2) + 1;
        var schedule = InverseSqrtLadderSchedule.Build(2, 1);
        var trace = InverseSqrtLadderReference.Run(operand, schedule, seed);

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            InverseSqrtLadderReference.AssertTraceProperties(operand, 2, 1, seed, trace, "seed above Y*"));
    }
}
