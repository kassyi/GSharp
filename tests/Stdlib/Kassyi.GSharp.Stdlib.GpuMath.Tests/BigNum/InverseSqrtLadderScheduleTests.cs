#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The table of levels of the precision-doubling inverse square root: the words of each level, the sizes and shifts a
/// level needs, and the properties the error bound of the derivation rests on.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class InverseSqrtLadderScheduleTests
{
    /// <summary>
    /// The operand words <c>h</c> and margin words <c>m</c> to check: <c>h</c> from 1 to 64 and three larger ones,
    /// <c>m</c> from 0, 2 and <c>ceil((h - 1) / 2)</c> (the margin <c>SqrtFloor</c> uses for a root of <c>h - 1</c>
    /// words).
    /// </summary>
    public static TheoryData<int, int> ShapeInputs()
    {
        var data = new TheoryData<int, int>();
        foreach (var h in Enumerable.Range(1, 64).Concat([100, 1000, 5956]))
        {
            foreach (var m in new[] { 0, 2, h / 2 }.Distinct())
            {
                data.Add(h, m);
            }
        }

        return data;
    }

    /// <summary>Shapes with the words of every level, first level first.</summary>
    public static TheoryData<int, int, int[]> ListedLadders() => new()
    {
        // The smallest shapes: the last level is widened to 3 words, then the seed level of 2
        { 1, 0, [2, 3] },
        { 2, 0, [2, 3] },
        { 4, 1, [2, 3, 4] },
        // h = 1001, m = 501: p_F = 500 + 501 + 1 = 1002
        { 1001, 501, [2, 3, 5, 9, 17, 33, 64, 127, 252, 502, 1002] },
        // h = 5851, m = 2926: p_F = 2925 + 2926 + 1 = 5852, the example of the derivation
        { 5851, 2926, [2, 3, 4, 7, 13, 24, 47, 93, 184, 367, 733, 1464, 2927, 5852] },
    };

    // The words of the levels: p_F = max(3, floor(h / 2) + m + 1), each one below floor(p / 2) + 1 down to 3, and 2.
    // The examples are written out by hand from that rule, and the largest one is the example of the derivation.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `p = p / 2 + 1` -> `p = (p + 1) / 2`
    // input: 1001, 501 (the levels 1002 -> 501 instead of 502)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(ListedLadders))]
    public void Build_ListedShape_HasTheListedLevels(int operandWords, int marginWords, int[] expected)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);

        Assert.Equal(expected, schedule.Levels.ToArray().Select(level => level.P).ToArray());
        Assert.Equal(expected.Length, schedule.LevelCount);
    }

    // The levels start at 2 words and end at max(3, floor(h / 2) + m + 1); each level takes the one below as its Y_q,
    // and the first takes the initial guess, which has 2 words.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `var q = i == 0 ? 2 : levels[i - 1].P` -> `var q = i == 0 ? 3 : levels[i - 1].P`
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ShapeInputs))]
    public void Build_AnyShape_ChainsFromTwoWordsToTheLastLevel(int operandWords, int marginWords)
    {
        var levels = InverseSqrtLadderSchedule.Build(operandWords, marginWords).Levels.ToArray();

        Assert.Equal(Math.Max(3, operandWords / 2 + marginWords + 1), levels[^1].P);
        Assert.Equal(2, levels[0].P);
        Assert.Equal(2, levels[0].Q);
        for (var i = 1; i < levels.Length; i++)
        {
            Assert.Equal(levels[i - 1].P, levels[i].Q);
            Assert.True(levels[i].P > levels[i - 1].P, $"level {i}: the words do not grow");
            Assert.Equal(levels[i].P / 2 + 1, levels[i].Q);
        }
    }

    // The bound D < 2^(32 dw - 22) of the derivation needs 64 q >= 32 p + 32 (the square of Y_q has at least the
    // words of Y^2 / 2^(32 (p - 1))) and p - q <= dw - 1 (Y_q lacks at most dw - 1 low words of Y). ceil(p / 2) for q
    // fails the first one at every even p.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `p = p / 2 + 1` -> `p = (p + 1) / 2`
    // input: any shape with an even level above 2 words
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ShapeInputs))]
    public void Build_AnyShape_KeepsTheWordsOfTheLevelBelowWideEnough(int operandWords, int marginWords)
    {
        foreach (var level in InverseSqrtLadderSchedule.Build(operandWords, marginWords).Levels)
        {
            Assert.True(64 * level.Q >= 32 * level.P + 32, $"p={level.P} q={level.Q}: 64q < 32p + 32");
            Assert.True(level.P - level.Q <= level.Dw - 1, $"p={level.P} q={level.Q} dw={level.Dw}: p - q > dw - 1");
        }
    }

    // The transform length of a level holds its product A_k * S of p + 1 + a words and the products of the other
    // steps (Y_q^2 of 2q words, Y_q * D of q + dw words), and is a power of two no larger than needed. The last level
    // has no twiddle shift, and the shift of each level is the base-2 logarithm of the last length over its own.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:ProductLength `p + 1 + Math.Min(p + 1, operandWords)` -> `p + Math.Min(p + 1, operandWords)`
    // input: any shape; the product of a level then has one word too many for the length
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ShapeInputs))]
    public void Build_AnyShape_GivesEachLevelALengthThatHoldsItsProducts(int operandWords, int marginWords)
    {
        var levels = InverseSqrtLadderSchedule.Build(operandWords, marginWords).Levels.ToArray();
        var lastLength = levels[^1].Length;

        Assert.Equal(0, levels[^1].TwiddleShift);
        for (var i = 0; i < levels.Length; i++)
        {
            var level = levels[i];
            var productWords = level.P + 1 + level.AWords;
            Assert.True(level.Length >= productWords, $"p={level.P}: length {level.Length} < {productWords} words");
            Assert.True(level.Length >= 2 * level.Q && level.Length >= level.Q + level.Dw,
                $"p={level.P}: other products");
            var tight = level.Length == 2 || level.Length / 2 < productWords;
            Assert.True(int.IsPow2(level.Length) && level.Length >= 2 && tight,
                $"p={level.P}: length {level.Length} is not the smallest power of two");
            Assert.Equal(lastLength, level.Length << level.TwiddleShift);
            if (i > 0)
            {
                Assert.True(level.Length >= levels[i - 1].Length, $"p={level.P}: the length shrinks");
                Assert.True(level.TwiddleShift <= levels[i - 1].TwiddleShift, $"p={level.P}: the shift grows");
            }
        }
    }

    // The fields of a level, written from what each one means rather than from the formulas of the table:
    // S is the p + 1 words of Y_q^2 from SFirstWord up, A_k is the top a words of X, the constant is 2^(64p + 60) with
    // the zero words that A_k lacks (padWords) taken off, and D and dY are cut at the bits that scale each to its
    // words.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:CreateLevel `SFirstWord: 2 * q - p - 1` -> `SFirstWord: p >= 4 && p % 2 == 0 ? 0 : 2 * q - p - 1`
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:CreateLevel `DShiftBits: 32 * a + 28` -> `DShiftBits: 32 * a + 29`
    // input: any shape; p = 4 has q = 3 and an even p
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(ShapeInputs))]
    public void Build_AnyShape_GivesEachLevelItsSizesAndShifts(int operandWords, int marginWords)
    {
        foreach (var level in InverseSqrtLadderSchedule.Build(operandWords, marginWords).Levels)
        {
            var p = level.P;
            var padWords = Math.Max(0, p + 1 - operandWords);

            // D has ceil(p / 2) words, at least 2
            Assert.Equal(Math.Max(2, (p + 1) / 2), level.Dw);
            // A_k is the top p + 1 words of X, or all of X
            Assert.Equal(p + 1 - padWords, level.AWords);
            Assert.Equal(operandWords - level.AWords, level.AFirstWord);
            // S has exactly p + 1 words of the 2q words of the square, which drops 0 or 1 word at the bottom
            Assert.Equal(p + 1, 2 * level.Q - level.SFirstWord);
            Assert.InRange(level.SFirstWord, 0, 1);
            // 2^(64p + 60) at the scale of A_k without its zero pad words, and D = floor(R / 2^(32p + 60)) at
            // that scale
            Assert.Equal(64 * p + 60 - 32 * padWords, level.OneBit);
            Assert.Equal(32 * p + 60 - 32 * padWords, level.DShiftBits);
            // dY = floor(Y_q * D / 2^(32 q + 1))
            Assert.Equal(32 * level.Q + 1, level.DyShiftBits);
        }
    }

    // The result x = floor(Y_F / 2^s) with s = 32 p_F - 16 h - 32 m - 2: 30 guard bits for an even h, 14 for an odd
    // one, more when the last level is widened to 3 words; never negative.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `32 * lastWords - 16 * operandWords - 32 * marginWords - 2` -> `32 * lastWords - 16 * operandWords - 32 * marginWords - 3`
    // input: h = 2, m = 0 (30 guard bits expected)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ShapeInputs))]
    public void Build_AnyShape_LeavesAtLeastTheGuardBitsBelowTheResult(int operandWords, int marginWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var lastWords = schedule.Levels[^1].P;

        Assert.Equal(32 * lastWords - 16 * operandWords - 32 * marginWords - 2, schedule.OutShift);
        Assert.True(schedule.OutShift >= (operandWords % 2 == 0 ? 30 : 14), $"s = {schedule.OutShift}");
    }

    // A shape near the largest product a mega-kernel can have (2^24 words) has about 25 levels, so a buffer of 40
    // entries suffices; a smaller one runs out of room here.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `stackalloc int[40]` -> `stackalloc int[20]`
    // input: h = m = 2^22 (the last level has 2^21 + 2^22 + 1 words)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Build_LargestShape_FitsTheLevelBuffer()
    {
        var schedule = InverseSqrtLadderSchedule.Build(1 << 22, 1 << 22);

        Assert.True(schedule.LevelCount is > 20 and <= 26, $"{schedule.LevelCount} levels");
        Assert.Equal(2, schedule.Levels[0].P);
    }

    // The operand needs a word, the margin cannot be negative, and the last product cannot have more words than the
    // transform length of a mega-kernel allows.
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(1, -1)]
    public void Build_OutOfRangeShape_ThrowsArgumentOutOfRangeException(int operandWords, int marginWords)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InverseSqrtLadderSchedule.Build(operandWords, marginWords));
    }

    // The widest product A_k * S of the last level, p_F + 1 + min(p_F + 1, h) words, is at most 2^24 (the most a
    // mega-kernel transforms); one word more is an error that names the larger of the two parameters. The guard
    // compares the product, not the words of the last level: h = 2^24 - 2 has a last level of only 2^23 words.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `productWords > CooperativeMegaKernelLauncher.MaxProductWords` -> `productWords >= CooperativeMegaKernelLauncher.MaxProductWords`
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `productWords > CooperativeMegaKernelLauncher.MaxProductWords` -> `productWords > long.MaxValue`
    // input: (2^24 - 3, 0) has exactly 2^24 words and passes; (2^24 - 2, 0) has two more
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData((1 << 24) - 2, 0, "operandWords")]
    [InlineData(1 << 24, 0, "operandWords")]
    [InlineData(1, 1 << 24, "marginWords")]
    [InlineData(1 << 23, 1 << 23, "operandWords")]
    [InlineData(int.MaxValue, int.MaxValue, "operandWords")]
    public void Build_ProductBeyondTheMegaKernelLimit_ThrowsArgumentExceptionNamingTheParameter(
        int operandWords, int marginWords, string parameterName)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => InverseSqrtLadderSchedule.Build(operandWords, marginWords));

        Assert.Equal(parameterName, exception.ParamName);
    }

    // The product of exactly 2^24 words is still allowed: h = 2^24 - 3 has p_F = 2^23 - 1 and a product of
    // 2^23 + 2^23 words, and its last level transforms 2^24 points.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:Build `productWords > CooperativeMegaKernelLauncher.MaxProductWords` -> `productWords >= CooperativeMegaKernelLauncher.MaxProductWords`
    // input: (2^24 - 3, 0)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData((1 << 24) - 3, 0)]
    [InlineData(1, (1 << 24) - 3)]
    public void Build_ProductOfExactlyTheMegaKernelLimit_BuildsTheLadder(int operandWords, int marginWords)
    {
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);

        Assert.Equal(1 << 24, schedule.Levels[^1].Length);
        Assert.Equal(0, schedule.Levels[^1].TwiddleShift);
    }

    // The launcher splits the ladder at the first level above a length, which needs the lengths to never decrease; a
    // schedule that decreases is refused, and equal neighbours (the common case below 1024 points) are allowed.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/InverseSqrtLadderSchedule.cs:ThrowIfLengthsDecrease
    //         `levels[i].Length < levels[i - 1].Length` -> `levels[i].Length <= levels[i - 1].Length`
    // mutant: InverseSqrtLadderSchedule.cs:ThrowIfLengthsDecrease `levels[i].Length < levels[i - 1].Length` ->
    //         `levels[i].Length > levels[i - 1].Length`
    // equivalent: removing the call in Build, because the lengths of the levels that Build makes never decrease (p
    // grows, and so does the product), so no input reaches the throw through Build
    // input: lengths (8, 4) refused; (8, 8, 16), (8) and none accepted
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(new[] { 8, 4 }, false)]
    [InlineData(new[] { 4, 8, 8, 4 }, false)]
    [InlineData(new[] { 8, 8, 16 }, true)]
    [InlineData(new[] { 8 }, true)]
    [InlineData(new int[0], true)]
    public void ThrowIfLengthsDecrease_LengthsOfLevels_ThrowsOnlyWhenOneDecreases(int[] lengths, bool accepted)
    {
        var levels = lengths.Select(length => new InverseSqrtLadderLevel(
            P: 3, Q: 2, Dw: 2, AWords: 3, AFirstWord: 0, SFirstWord: 0, Length: length, TwiddleShift: 0, OneBit: 0,
            DShiftBits: 0, DyShiftBits: 0)).ToArray();

        var act = () => InverseSqrtLadderSchedule.ThrowIfLengthsDecrease(levels);

        if (accepted)
        {
            act();
        }
        else
        {
            Assert.Throws<InvalidOperationException>(act);
        }
    }
}
