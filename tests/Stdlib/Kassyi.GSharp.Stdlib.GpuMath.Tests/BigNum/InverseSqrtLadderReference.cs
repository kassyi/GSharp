#nullable enable
using System.Globalization;
using System.Text.Json;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The precision-doubling ladder of the inverse square root in <see cref="BigInteger"/>: every level of an
/// <see cref="InverseSqrtLadderSchedule"/> run from the table row alone, the checks that the derivation proves for each
/// level, and the golden values of the reference model it was derived from.
/// </summary>
internal static class InverseSqrtLadderReference
{
    /// <summary>The seed contract: <c>0 &lt;= Y*(2) - Y0 &lt;= 2^34</c>.</summary>
    internal static readonly BigInteger SeedTolerance = BigInteger.One << 34;

    private static readonly Lazy<IReadOnlyList<GoldenCase>> s_golden = new(LoadGolden);

    /// <summary>The golden cases of the reference model.</summary>
    internal static IReadOnlyList<GoldenCase> Golden => s_golden.Value;

    /// <summary>
    /// One level as <see cref="Run"/> computed it from <see cref="Row"/>.
    /// </summary>
    /// <param name="Row">The table row the level was run from.</param>
    /// <param name="EntryY">The input <c>Y_q * 2^(32 (p - q))</c> at the scale of the level.</param>
    /// <param name="Residual">The residual <c>R = 2^OneBit - A_k * S</c>, signed so that a violated invariant
    /// shows.</param>
    /// <param name="D">The scaled residual <c>D = floor(R / 2^DShiftBits)</c>, signed.</param>
    /// <param name="Y">The result <c>Y'</c> of the level.</param>
    internal readonly record struct Level(
        InverseSqrtLadderLevel Row,
        BigInteger EntryY,
        BigInteger Residual,
        BigInteger D,
        BigInteger Y);

    /// <summary>The levels of a run and the result <c>x = floor(Y_F / 2^s)</c>.</summary>
    internal sealed record Trace(IReadOnlyList<Level> Levels, BigInteger X);

    /// <summary>One golden case: an operand, a first <c>Y</c>, every level of the model and its result.</summary>
    internal sealed record GoldenCase(
        int OperandWords,
        int MarginWords,
        string Label,
        BigInteger Operand,
        BigInteger Seed,
        IReadOnlyList<(int Words, BigInteger Y, BigInteger D)> Levels,
        int OutShift,
        BigInteger X);

    /// <summary><c>floor(value / 2^bits)</c> for a non-negative <paramref name="bits"/>, an exact left shift for a
    /// negative one.</summary>
    internal static BigInteger Shift(BigInteger value, int bits) => bits >= 0 ? value >> bits : value << -bits;

    /// <summary>
    /// Runs every level of <paramref name="schedule"/> from <paramref name="seed"/> on
    /// <paramref name="operand"/> of <paramref name="operandWords"/> words, using only the fields of each row.
    /// </summary>
    internal static Trace Run(BigInteger operand, InverseSqrtLadderSchedule schedule, BigInteger seed)
    {
        var levels = new List<Level>(schedule.LevelCount);
        var y = seed;
        foreach (var row in schedule.Levels)
        {
            // S = words SFirstWord .. 2q of Y_q^2, then A_k from word AFirstWord of the operand
            var s = Shift(y * y, 32 * row.SFirstWord);
            var aTop = operand >> (32 * row.AFirstWord);
            var residual = (BigInteger.One << row.OneBit) - aTop * s;
            var d = Shift(residual, row.DShiftBits);
            var dy = (y * d) >> row.DyShiftBits;
            var entry = y << (32 * (row.P - row.Q));
            y = entry + dy - 1;
            levels.Add(new Level(row, entry, residual, d, y));
        }

        return new Trace(levels, y >> schedule.OutShift);
    }

    /// <summary><c>floor(2^exponent / sqrt(operand))</c> as <c>isqrt(floor(2^(2 exponent) / operand))</c>.</summary>
    internal static BigInteger FloorScaledInverseSqrt(BigInteger operand, int exponent) =>
        InverseSqrtDoublingReference.FloorScaledInverseSqrt(operand, exponent);

    /// <summary>
    /// The exact <c>Y*(2) = floor(2^(16h + 62) / sqrt(X))</c>, the best first <c>Y</c> that the seed contract allows.
    /// </summary>
    internal static BigInteger SeedTarget(BigInteger operand, int operandWords) =>
        FloorScaledInverseSqrt(operand, 16 * operandWords + 62);

    /// <summary>
    /// The operands of the reference model of <paramref name="operandWords"/> words: the power of four, its
    /// neighbours, patterns of ones, near squares and seeded random values, each named.
    /// </summary>
    internal static List<(string Name, BigInteger Value)> Operands(int operandWords, Random random)
    {
        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        var operands = new List<(string, BigInteger)>
        {
            ("2^(32h-2), the power of four", low),
            ("2^(32h-2) + 1", low + 1),
            ("top bit only", high >> 1),
            ("top bit - 1", (high >> 1) - 1),
            ("top bit + 1", (high >> 1) + 1),
            ("all ones", high - 1),
            ("0x40000000 then ones", low + (BigInteger.One << (32 * operandWords - 32)) - 1),
            ("0xAAAA...", RepeatedHex('A', 8 * operandWords)),
            ("0x5555...", RepeatedHex('5', 8 * operandWords)),
            ("random top word, zeros below", RandomWord(random, 1 << 30) << (32 * operandWords - 32)),
        };

        var rootLow = BigInteger.One << (16 * operandWords - 1);
        var rootHigh = (BigInteger.One << (16 * operandWords)) - 1;
        BigInteger[] roots =
        [
            rootLow, rootLow + 1, rootHigh, rootHigh - 1, RandomBelow(random, rootLow, rootHigh),
            RandomBelow(random, rootLow, rootHigh),
        ];
        foreach (var root in roots)
        {
            foreach (var delta in new[] { -1, 0, 1 })
            {
                operands.Add(($"near square {delta:+0;-0;+0}", root * root + delta));
            }
        }

        for (var i = 0; i < 8; i++)
        {
            operands.Add(("random", RandomBelow(random, low, high)));
        }

        return operands.Where(o => o.Item2 >= low && o.Item2 < high).ToList();
    }

    /// <summary>The first <c>Y</c> values the seed contract allows for <paramref name="operand"/>: the exact
    /// <c>Y*(2)</c>, one below, a middle one and the two ends of the allowed range.</summary>
    internal static List<(string Name, BigInteger Seed)> Seeds(BigInteger operand, int operandWords)
    {
        var target = SeedTarget(operand, operandWords);
        return
        [
            ("exact", target),
            ("exact - 1", target - 1),
            ("middle", target - (SeedTolerance >> 1)),
            ("worst - 2", target - SeedTolerance + 2),
            ("worst", target - SeedTolerance),
        ];
    }

    /// <summary>
    /// Asserts everything the derivation proves about <paramref name="trace"/>: the seed contract, and for every
    /// level the entry bound, the sign of <c>R</c>, the width of <c>D</c>, the cyclic product, the strict exit bound
    /// and the error bound; then the guard bits and the contract on <c>x</c>.
    /// </summary>
    internal static void AssertTraceProperties(BigInteger operand, int operandWords, int marginWords,
        BigInteger seed, Trace trace, string where)
    {
        // The seed lies in [Y*(2) - 2^34, Y*(2)]
        var target = SeedTarget(operand, operandWords);
        Assert.True(seed <= target && target - seed <= SeedTolerance, $"{where}: seed outside the contract");

        foreach (var level in trace.Levels)
        {
            AssertLevelProperties(operand, operandWords, level, where);
        }

        // The guard bits and the width of the result
        var outShift = trace.Levels[^1].Row.P * 32 - 16 * operandWords - 32 * marginWords - 2;
        var resultLimit = BigInteger.One << (32 * (operandWords + marginWords));
        Assert.True(outShift >= 14 && trace.X.Sign >= 0 && trace.X < resultLimit,
            $"{where}: guard bits or width of x");

        // The contract: 0 <= floor(2^B / sqrt(X)) - x <= 1
        var error = FloorScaledInverseSqrt(operand, 32 * (operandWords + marginWords)) - trace.X;
        Assert.True(error >= 0 && error <= 1, $"{where}: floor(2^B / sqrt(X)) - x = {error}");
    }

    // The checks of one level: the one-sided invariant at entry and exit, R >= 0, the width of D, the cyclic product
    // and the error bound
    private static void AssertLevelProperties(BigInteger operand, int operandWords, Level level, string where)
    {
        var row = level.Row;
        var at = $"{where} p={row.P}";
        var exponent = 32 * operandWords - 4 + 64 * row.P; // Y*(p)^2 * X = 2^exponent

        // The invariant is one-sided: the entry is at most Y*(p) (read on the squared values, so that no
        // rounding enters) and the exit is strictly below it.
        Assert.True(level.EntryY * level.EntryY * operand <= BigInteger.One << exponent, $"{at}: entry above Y*");
        Assert.True(level.Y * level.Y * operand < BigInteger.One << exponent, $"{at}: exit not strictly below Y*");

        // The unsigned subtraction never borrows.
        Assert.True(level.Residual.Sign >= 0, $"{at}: R is negative");

        // D fits its dw words with 22 bits to spare.
        Assert.True(DFits(level), $"{at}: D = {level.D} does not fit 32 * {row.Dw} - 22 bits");

        // A cyclic product of the (p + dw + 2) words of the unscaled R recovers R: the same words less the words
        // that A_k lacks in the scaled residual.
        var cyclicWords = row.AWords + row.Dw + 1;
        var modulus = (BigInteger.One << (32 * cyclicWords)) - 1;
        var yq = level.EntryY >> (32 * (row.P - row.Q));
        var product = (operand >> (32 * row.AFirstWord)) * Shift(yq * yq, 32 * row.SFirstWord);
        var recovered = ((BigInteger.One << row.OneBit) % modulus - product % modulus + modulus) % modulus;
        Assert.True(level.Residual < modulus && recovered == level.Residual, $"{at}: cyclic product");

        // The error of the level: at most 99 at the seed level, 9/4 + 2^-16 above, as (Y + e)^2 X >= 2^exponent
        // (the second form scaled by 2^32 to stay in integers).
        var reachesTarget = row.P == 2
            ? (level.Y + 99) * (level.Y + 99) * operand >= BigInteger.One << exponent
            : Square((level.Y << 16) + 9 * (BigInteger.One << 14) + 1) * operand
                >= BigInteger.One << (exponent + 32);
        Assert.True(reachesTarget, $"{at}: error above the bound");
    }

    /// <summary>Whether <c>0 &lt;= D &lt; 2^(32 dw - 22)</c> holds for <paramref name="level"/>.</summary>
    internal static bool DFits(Level level) =>
        level.D.Sign >= 0 && level.D < BigInteger.One << (32 * level.Row.Dw - 22);

    /// <summary>The golden cases as (index, label).</summary>
    public static TheoryData<int, string> GoldenCases()
    {
        var data = new TheoryData<int, string>();
        for (var index = 0; index < Golden.Count; index++)
        {
            data.Add(index, Golden[index].Label);
        }

        return data;
    }

    private static BigInteger Square(BigInteger value) => value * value;

    private static BigInteger RepeatedHex(char digit, int count) =>
        BigInteger.Parse(string.Concat("0", new string(digit, count)), NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture);

    private static BigInteger RandomWord(Random random, int minimum) =>
        (uint)random.NextInt64(minimum, 1L << 32);

    /// <summary>A value in <c>[low, high)</c>, close to uniform for the wide ranges used here.</summary>
    internal static BigInteger RandomBelow(Random random, BigInteger low, BigInteger high)
    {
        var span = high - low;
        Span<byte> bytes = stackalloc byte[(int)(span.GetBitLength() / 8) + 2];
        random.NextBytes(bytes);
        return low + new BigInteger(bytes, isUnsigned: true) % span;
    }

    private static IReadOnlyList<GoldenCase> LoadGolden()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "BigNum", "TestData", "InverseSqrtLadderGolden.json");
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var cases = new List<GoldenCase>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            var levels = new List<(int Words, BigInteger Y, BigInteger D)>();
            foreach (var level in element.GetProperty("levels").EnumerateArray())
            {
                levels.Add((
                    level.GetProperty("p").GetInt32(),
                    InverseSqrtDoublingReference.ReadHex(level, "Y"),
                    BigInteger.Parse(InverseSqrtDoublingReference.GetString(level, "D"),
                        CultureInfo.InvariantCulture)));
            }

            cases.Add(new GoldenCase(
                element.GetProperty("h").GetInt32(),
                element.GetProperty("m").GetInt32(),
                InverseSqrtDoublingReference.GetString(element, "label"),
                InverseSqrtDoublingReference.ReadHex(element, "X"),
                InverseSqrtDoublingReference.ReadHex(element, "Y0"),
                levels,
                element.GetProperty("s").GetInt32(),
                InverseSqrtDoublingReference.ReadHex(element, "x")));
        }

        return cases;
    }
}
