#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The first <c>Y</c> that the ladder starts from: the initial guess of <c>SqrtFloor</c> for the scale of
/// <c>Y*(2)</c> keeps the seed contract <c>0 &lt;= Y*(2) - Y0 &lt;= 2^34</c> that the error bound of the first level
/// rests on, and the whole ladder run from it meets the contract on the result.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class InverseSqrtLadderSeedTests
{
    /// <summary>The operand words of the seed check: 2 to 32 and two wide ones.</summary>
    public static TheoryData<int> OperandWordCounts() =>
        [.. Enumerable.Range(2, 31), 100, 1000];

    /// <summary>
    /// The seed that <c>SqrtFloor</c> computes for <paramref name="operand"/> of <paramref name="operandWords"/> words
    /// at <c>targetBits = 16h + 62</c>, through the pure host function that takes the leading 64 bits.
    /// </summary>
    internal static BigInteger ProductSeed(BigInteger operand, int operandWords)
    {
        var actualBits = (int)operand.GetBitLength();
        var leadingBits = actualBits >= 64
            ? (ulong)(operand >> (actualBits - 64))
            : (ulong)(operand << (64 - actualBits));
        return GpuBigIntDivRem.InitialGuessSquareRootFromLeadingBits(actualBits, leadingBits, 16 * operandWords + 62);
    }

    // The operands the contract is stated for: normalized, with bit length 32h or 32h - 1.
    private static List<(string Name, BigInteger Value)> SeedOperands(int operandWords, Random random)
    {
        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        var operands = new List<(string, BigInteger)>
        {
            ("all ones", high - 1),
            ("2^(32h-2)", low),
            ("2^(32h-1)", high >> 1),
            ("2^(32h-1) - 1", (high >> 1) - 1),
        };

        for (var i = 0; i < 40; i++)
        {
            var upperHalf = high >> 1;
            operands.Add(("random 32h bits", upperHalf | InverseSqrtLadderReference.RandomBelow(random, 0, upperHalf)));
            operands.Add(("random 32h - 1 bits", low | InverseSqrtLadderReference.RandomBelow(random, 0, low)));
        }

        var rootBase = GpuBigIntSqrtTests.FloorSqrt(BigInteger.One << (32 * operandWords - 1));
        for (var i = 0; i < 10; i++)
        {
            var root = rootBase + InverseSqrtLadderReference.RandomBelow(random, 0, BigInteger.One << 20);
            operands.Add(("square", root * root));
        }

        return operands.Where(o => o.Item2 >= low && o.Item2 < high).ToList();
    }

    // The contract of the first level: 0 <= floor(2^(16h + 62) / sqrt(X)) - Y0 <= 2^34, with Y*(2) from the identity
    // floor(2^t / sqrt(X)) = isqrt(floor(2^(2t) / X)), not from a correction loop. The inputs are the extremes of the
    // range (all ones, the power of four, the top bit and one below), random values of both bit lengths and squares.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/GpuBigIntDivRem.cs:InitialGuessFromTop `(BigInteger.One << 62) / root` -> `(BigInteger.One << 62) / root + 1`
    // input: h = 2, X = 2^64 - 1 (the seed lands one above the target)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(OperandWordCounts))]
    public void InitialGuess_NormalizedOperand_StaysWithinTheSeedContract(int operandWords)
    {
        var random = new Random(7 + operandWords);

        foreach (var (name, operand) in SeedOperands(operandWords, random))
        {
            var seed = ProductSeed(operand, operandWords);
            var distance = InverseSqrtLadderReference.SeedTarget(operand, operandWords) - seed;

            Assert.True(distance.Sign >= 0 && distance <= InverseSqrtLadderReference.SeedTolerance,
                $"h={operandWords} {name} X={operand:X}: Y*(2) - Y0 = {distance}");
        }
    }

    // The named operand where the distance is smallest: the seed of all ones is the target itself or one below, and a
    // seed one too large (the mutant) is a negative distance.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/GpuBigIntDivRem.cs:InitialGuessFromTop `(BigInteger.One << 62) / root` -> `(BigInteger.One << 62) / root + 1`
    // input: h = 2, X = 2^64 - 1
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void InitialGuess_TwoWordsOfOnes_IsNotAboveTheTarget()
    {
        var operand = (BigInteger.One << 64) - 1;

        var seed = ProductSeed(operand, 2);

        Assert.True(seed <= InverseSqrtLadderReference.SeedTarget(operand, 2));
    }

    // The ladder run from the seed of SqrtFloor, with the margin SqrtFloor uses, lands on the contract
    // 0 <= floor(2^B / sqrt(X)) - x <= 1 with every property of the derivation, for the same operands.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/GpuBigIntDivRem.cs:InitialGuessFromTop `(BigInteger.One << 62) / root` -> `(BigInteger.One << 62) / root + 1`
    // input: h = 2, X = 2^64 - 1
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(OperandWordCounts))]
    public void Run_FromTheSeedOfSqrtFloor_MeetsTheContract(int operandWords)
    {
        // SqrtFloor: h = n + 1 and m = ceil(n / 2) for a root of n words
        var marginWords = operandWords / 2;
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(31 + operandWords);

        foreach (var (name, operand) in SeedOperands(operandWords, random).Take(24))
        {
            var seed = ProductSeed(operand, operandWords);
            var trace = InverseSqrtLadderReference.Run(operand, schedule, seed);

            InverseSqrtLadderReference.AssertTraceProperties(operand, operandWords, marginWords, seed, trace,
                $"h={operandWords} m={marginWords} {name}");
        }
    }
}
