#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties of the addition and subtraction that run as two passes over the whole grid (BigIntWideOps.AddSubtract
// above GridWideAddSubtract.MinWordsOverride words, in tiles of TileWordsOverride words), against a BigInteger oracle.
// The tiles are made small so that every boundary of the carry chain is crossed with few words:
// - a + b and a - b are exact when the value fits the result width, whatever the operand widths (a missing word reads
//   as zero), also when the carry or the borrow runs through every tile, stops one word before, at or one word after a
//   tile boundary, and when the operands are wider than the result (their high words are zero or the carry makes them
//   zero);
// - a value that does not fit, and a difference below zero, are reported once as the same domain errors as the
//   one-block kernel, for the same input: the carry out of the top word, a non-zero word above the result that only a
//   carry makes non-zero, and a word above the result that only a carry makes zero;
// - in ModuloMode the result is the value modulo 2^(32 resultWords) and nothing is reported;
// - the result may be an operand (in place) or both operands may be the same buffer.
// Every expected value is computed on the host from the input values.
//
// Each check fails under a one-line change of the kernels or of the choice of path; the input that makes it fail is
// named by the shape (GridWideCases.Shapes) and the result width (GridWideCases.ResultWords):
// - the carry into a tile includes the tile's own summary (CarryThroughEveryTile, CarryEndsAtTileBoundary):
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:ScanTileSummaries `chain[TileFlagWord] = carryIn;` -> `chain[TileFlagWord] = g | (p & carryIn);`
// - a tile that passes a carry through is not seen as one (CarryThroughEveryTile, BorrowThroughEveryTile):
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:ScanTileSummaries `uint p = valid ? (packed >> 1) & 1u : 1u;` -> `uint p = valid ? 0u : 1u;`
// - the +1 of a two's complement difference is not carried into tile 0 (any subtraction):
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:ScanTileSummaries `uint blockCarryIn = subtract ? 1u : 0u;` -> `uint blockCarryIn = 0u;`
// - the words above the result are judged as if no carry came in (the zero high words of a difference that fits):
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:ScanTileSummaries `(carryIn != 0u ? packed >> 3 : packed >> 2)` -> `packed >> 2`
// - the tile flag of "every word passes a carry" is always set:
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:AddTileWords `uint propagate = chain[TileFlagWord] == 0u ? TilePropagateBit : 0u;` -> `uint propagate = TilePropagateBit;`
// - the carry that a tile passes on to the words above the result ignores the words before:
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:AddTileWords `carryWithCarry = carryBefore | (notAllPropagate == 0u ? 1u : 0u);` -> `carryWithCarry = carryBefore;`
// - the carry ripples past the end of its tile into the next tile's words (CarryEndsAtTileBoundary):
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:AddSubWideCarryKernel `int lowEnd = tileEnd < resultWords ? tileEnd : resultWords;` -> `int lowEnd = resultWords;`
// - the choice of path is reversed (BigIntWideOpsGridWidePathTests):
//   // mutant: GridWideAddSubtract.cs:Applies `words > (MinWordsOverride ?? DefaultMinWords)` -> `words <= (MinWordsOverride ?? DefaultMinWords)`
// Equivalent: the loop of an increment that stops when the carry is gone (a time saving only):
//   // mutant: GpuBigIntWideKernels.GridWide.cu.cs:IncrementTileWords `offset < end && blockCarryIn != 0u` -> `offset < end` (the words after the carry is gone are written back unchanged)

/// <summary>Runs a test body with the grid-wide addition and subtraction forced on small operands.</summary>
internal sealed class GridWideAddSubtractScope : IDisposable
{
    public GridWideAddSubtractScope(int minWords, int tileWords)
    {
        GridWideAddSubtract.MinWordsOverride = minWords;
        GridWideAddSubtract.TileWordsOverride = tileWords;
    }

    public void Dispose()
    {
        GridWideAddSubtract.MinWordsOverride = null;
        GridWideAddSubtract.TileWordsOverride = null;
    }
}

/// <summary>One pair of operands of the grid-wide addition and subtraction.</summary>
internal sealed record GridWideShape(string Name, BigInteger A, int AWords, BigInteger B, int BWords)
{
    public int Words => Math.Max(AWords, BWords);
}

/// <summary>The oracle of one addition or subtraction: the exact words, or the text the error message holds.</summary>
internal sealed record GridWideOutcome(uint[]? Limbs, string? Message);

/// <summary>Inputs and oracle shared by the grid-wide addition and subtraction tests.</summary>
internal static class GridWideCases
{
    public const uint Fill = 0xDEADBEEFu;

    public static IEnumerable<GridWideShape> Shapes(int w)
    {
        var rnd = new Random(7919 + w);
        var n3 = 3 * w;
        var n3p = (3 * w) + 1;
        var ones = (Func<int, BigInteger>)(words => WideCases.AllOnes(32 * words));
        var pow = (Func<int, BigInteger>)(words => BigInteger.One << (32 * words));

        // The carry runs through every tile into the word above them
        yield return new("CarryThroughEveryTile", ones(n3p), n3p, 1, 1);
        yield return new("CarryEndsAtTileBoundary", ones(2 * w), n3, 1, 1);
        yield return new("CarryEndsOneWordBefore", ones((2 * w) - 1), n3, 1, 1);
        yield return new("CarryEndsOneWordAfter", ones((2 * w) + 1), n3, 1, 1);
        yield return new("CarryEndsInTheLastWord", ones(n3 - 1), n3, 1, 1);

        // The borrow
        yield return new("BorrowThroughEveryTile", pow(n3p), n3p + 1, 1, 1);
        yield return new("BorrowEndsAtTileBoundary", pow(w), n3, 1, 1);
        yield return new("BorrowEndsOneWordAfter", pow(w + 1), n3, 1, 1);
        yield return new("ZeroAndOne", 0, n3, 1, 1);
        yield return new("OneAndTwo", 1, n3, 2, 1);

        // A middle tile of all-ones words with and without a carry into it
        yield return new("AllOnesTileWithoutCarry", ones(w) << (32 * w), n3, 1, 1);
        yield return new("AllOnesTileWithCarry", (ones(w) << (32 * w)) + ones(w), n3, 1, 1);

        var equal = Random(rnd, n3p);
        yield return new("EqualOperands", equal, n3p, equal, n3p);
        yield return new("OneTile", Random(rnd, w), w, Random(rnd, w), w);
        yield return new("OneTilePlusOneWord", Random(rnd, w + 1), w + 1, Random(rnd, w + 1), w + 1);
        yield return new("LastTileOneWord", Random(rnd, n3p), n3p, Random(rnd, n3p), n3p);
        yield return new("ShortB", Random(rnd, n3 + 5), n3 + 5, Random(rnd, 2), 2);
        yield return new("LongB", Random(rnd, 2), 2, Random(rnd, n3 + 5), n3 + 5);
        yield return new("LongBWithZeroHighWords", Random(rnd, n3 + 5), n3 + 5, Random(rnd, 3), n3 + w);
        yield return new("SmallInLargeBuffers", Random(rnd, 5), n3, Random(rnd, 3), n3);
        yield return new("DenseCarries", Dense(rnd, n3p), n3p, Dense(rnd, n3p), n3p);
        yield return new("DenseCarriesShortB", Dense(rnd, n3p), n3p, Dense(rnd, w + 3), w + 3);
    }

    public static IEnumerable<int> ResultWords(GridWideShape shape, int w) =>
        new[] { 1, w - 1, w, w + 1, (2 * w) + 3, shape.Words, shape.Words + 1 }
            .Where(words => words >= 1)
            .Distinct();

    // What the one-block kernel decides: a difference below zero, a value that needs more words than the result, or
    // the exact words (the value modulo the width in ModuloMode, which never fails)
    public static GridWideOutcome Expected(BigInteger a, BigInteger b, bool subtract, bool modulo, int resultWords)
    {
        var value = subtract ? a - b : a + b;
        var modulus = BigInteger.One << (32 * resultWords);
        if (modulo)
        {
            return new GridWideOutcome(Limbs((value % modulus + modulus) % modulus, resultWords), null);
        }

        if (value.Sign < 0)
        {
            return new GridWideOutcome(null, "below zero");
        }

        if (value >= modulus)
        {
            return new GridWideOutcome(null, subtract ? "A difference does not fit" : "A sum does not fit");
        }

        return new GridWideOutcome(Limbs(value, resultWords), null);
    }

    public static uint[] Limbs(BigInteger value, int words)
    {
        var limbs = new uint[words];
        value.WriteLimbs(limbs);
        return limbs;
    }

    public static GpuBigUInt Filled(GpuWorkspace workspace, int words) =>
        new(workspace, Enumerable.Repeat(Fill, words).ToArray());

    public static BigInteger Random(Random rnd, int words)
    {
        var limbs = new uint[words];
        for (var i = 0; i < words; i++)
        {
            limbs[i] = (uint)rnd.NextInt64(0, 1L << 32);
        }

        limbs[words - 1] |= 1u;
        return Value(limbs);
    }

    // Words that are all-ones or zero about as often as random, so that carries start and stop everywhere
    public static BigInteger Dense(Random rnd, int words)
    {
        var limbs = new uint[words];
        for (var i = 0; i < words; i++)
        {
            limbs[i] = rnd.Next(4) switch
            {
                0 => 0xFFFFFFFFu,
                1 => 0u,
                _ => (uint)rnd.NextInt64(0, 1L << 32)
            };
        }

        return Value(limbs);
    }

    private static BigInteger Value(uint[] limbs)
    {
        var bytes = new byte[limbs.Length * 4];
        Buffer.BlockCopy(limbs, 0, bytes, 0, bytes.Length);
        return new BigInteger(bytes, isUnsigned: true);
    }

    // The result of one call against the oracle: the words, or one error reported once at the first read
    public static void AssertOutcome(GpuWorkspace workspace, string label, GridWideOutcome expected,
        GpuBigUInt result)
    {
        var words = Array.Empty<uint>();
        var failure = Record.Exception(() => words = result.ToHostArray());
        if (expected.Limbs is { } limbs)
        {
            Assert.True(failure is null, $"{label}: unexpected {failure?.Message}");
            Assert.True(limbs.AsSpan().SequenceEqual(words), $"{label}: the words differ from the oracle");
        }
        else
        {
            Assert.True(failure is OverflowException, $"{label}: no error was reported ({expected.Message})");
            Assert.True((failure?.Message ?? string.Empty).Contains(expected.Message ?? string.Empty),
                $"{label}: the error is '{failure?.Message}', not '{expected.Message}'");
        }

        // Reported once: the first read took the error
        workspace.ThrowIfDeviceErrors();
    }
}

/// <summary>The grid-wide addition and subtraction on the GPU.</summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class BigIntWideOpsGridWideTests : IDisposable
{
    private readonly GpuTestWorkspace _testWorkspace;

    public BigIntWideOpsGridWideTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(1 << 16, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose() => _testWorkspace.Dispose();

    // The tile widths: one warp, three warps (a block that is not a power of two), and two chunks of 1024 words
    public static TheoryData<int> TileWidths() => new() { 32, 96, 2048 };

    [Theory]
    [MemberData(nameof(TileWidths))]
    [Scenario(TestScenario.Boundary)]
    public void AddSubtract_ShapesAcrossTileBoundaries_FollowBigInteger(int tileWords)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 4, tileWords);
        var calls = 0;
        foreach (var shape in GridWideCases.Shapes(tileWords))
        {
            foreach (var resultWords in GridWideCases.ResultWords(shape, tileWords))
            {
                foreach (var subtract in new[] { false, true })
                {
                    calls++;
                    var label = $"{shape.Name} {(subtract ? "a-b" : "a+b")} result {resultWords} words, tile {tileWords}";
                    using var a = WideCases.Operand(Workspace, shape.A, shape.AWords);
                    using var b = WideCases.Operand(Workspace, shape.B, shape.BWords);
                    using var result = GridWideCases.Filled(Workspace, resultWords);

                    BigIntWideOps.AddSubtract(a, b, result, subtract);

                    GridWideCases.AssertOutcome(Workspace, label,
                        GridWideCases.Expected(shape.A, shape.B, subtract, modulo: false, resultWords), result);
                }
            }
        }

        AssertEveryCallRanGridWide(calls);
    }

    [Theory]
    [MemberData(nameof(TileWidths))]
    [Scenario(TestScenario.Boundary)]
    public void AddSubtractModulo_ShapesAcrossTileBoundaries_WrapsAndReportsNothing(int tileWords)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 4, tileWords);
        var calls = 0;
        foreach (var shape in GridWideCases.Shapes(tileWords))
        {
            foreach (var resultWords in GridWideCases.ResultWords(shape, tileWords))
            {
                foreach (var subtract in new[] { false, true })
                {
                    calls++;
                    var label = $"{shape.Name} {(subtract ? "a-b" : "a+b")} modulo {resultWords} words, tile {tileWords}";
                    using var a = WideCases.Operand(Workspace, shape.A, shape.AWords);
                    using var b = WideCases.Operand(Workspace, shape.B, shape.BWords);
                    using var result = GridWideCases.Filled(Workspace, resultWords);

                    BigIntWideOps.AddSubtractModulo(a, b, result, subtract);

                    GridWideCases.AssertOutcome(Workspace, label,
                        GridWideCases.Expected(shape.A, shape.B, subtract, modulo: true, resultWords), result);
                }
            }
        }

        AssertEveryCallRanGridWide(calls);
    }

    [Theory]
    [MemberData(nameof(TileWidths))]
    [Scenario(TestScenario.Boundary)]
    public void AddSubtract_ResultIsAnOperand_FollowsBigInteger(int tileWords)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 4, tileWords);
        var words = (3 * tileWords) + 5;
        var rnd = new Random(104729 + tileWords);

        // The large value has a top word of 1 and the small one five words fewer, so that the sum fits and the
        // difference is not below zero.
        var small = GridWideCases.Dense(rnd, words - 5);
        var large = GridWideCases.Dense(rnd, words - 1) + (BigInteger.One << (32 * (words - 1)));
        var sum = large + small;

        // Add in place of a, add in place of b, subtract in place of a, subtract in place of b
        using (var a = WideCases.Operand(Workspace, large, words))
        using (var b = WideCases.Operand(Workspace, small, words - 5))
        {
            BigIntWideOps.AddSubtract(a, b, a, subtract: false);
            Assert.True(GridWideCases.Limbs(sum, words).AsSpan().SequenceEqual(a.ToHostArray()), "a += b in place of a");
        }

        using (var a = WideCases.Operand(Workspace, small, words - 5))
        using (var b = WideCases.Operand(Workspace, large, words))
        {
            BigIntWideOps.AddSubtract(a, b, b, subtract: false);
            Assert.True(GridWideCases.Limbs(sum, words).AsSpan().SequenceEqual(b.ToHostArray()), "b = a + b in place of b");
        }

        using (var a = WideCases.Operand(Workspace, large, words))
        using (var b = WideCases.Operand(Workspace, small, words - 5))
        {
            BigIntWideOps.AddSubtract(a, b, a, subtract: true);
            Assert.True(GridWideCases.Limbs(large - small, words).AsSpan().SequenceEqual(a.ToHostArray()),
                "a -= b in place of a");
        }

        // b is as wide as the result, with the small value in it
        using (var a = WideCases.Operand(Workspace, large, words))
        using (var b = WideCases.Operand(Workspace, small, words))
        {
            BigIntWideOps.AddSubtract(a, b, b, subtract: true);
            Assert.True(GridWideCases.Limbs(large - small, words).AsSpan().SequenceEqual(b.ToHostArray()),
                "b = a - b in place of b");
        }

        Workspace.ThrowIfDeviceErrors();
        AssertEveryCallRanGridWide(4);
    }

    [Theory]
    [MemberData(nameof(TileWidths))]
    [Scenario(TestScenario.Boundary)]
    public void AddSubtract_SubtractingABufferFromItself_IsZero(int tileWords)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 4, tileWords);
        var words = (3 * tileWords) + 1;
        var value = GridWideCases.Dense(new Random(1299709 + tileWords), words);

        // a - a into another buffer, and a -= a in place: the borrow chain is all propagate
        using var a = WideCases.Operand(Workspace, value, words);
        using var result = GridWideCases.Filled(Workspace, words);
        BigIntWideOps.AddSubtract(a, a, result, subtract: true);
        Assert.True(new uint[words].AsSpan().SequenceEqual(result.ToHostArray()), "a - a into another buffer");

        BigIntWideOps.AddSubtract(a, a, a, subtract: true);
        Assert.True(new uint[words].AsSpan().SequenceEqual(a.ToHostArray()), "a -= a in place");
        Workspace.ThrowIfDeviceErrors();
        AssertEveryCallRanGridWide(2);
    }

    // The tests are worth nothing when the one-block kernel ran: every call of the test took the two passes
    private void AssertEveryCallRanGridWide(int calls)
    {
        Assert.Equal(calls, Workspace.AddSubtractLaunches.GridWideRuns);
        Assert.Equal(0, Workspace.AddSubtractLaunches.SingleBlockRuns);
    }
}
