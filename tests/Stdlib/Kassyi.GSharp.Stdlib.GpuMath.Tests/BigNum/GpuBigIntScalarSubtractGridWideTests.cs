#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties of GpuBigIntMath.Sub(a, uint, result) when it runs as two passes over the whole grid (above
// GridWideAddSubtract.MinWordsOverride words, in tiles of TileWordsOverride words), against a BigInteger oracle:
// - a - s is exact, also when the borrow runs through every tile or stops one word before, at or one word after a tile
//   boundary, and the words of a wider result above the difference are cleared;
// - a difference below zero is reported once, whatever the result width, as the scalar subtraction reports it;
// - the result may be the operand itself.
// Every expected value is computed on the host from the input values.
//
// Each check fails under a one-line change of the scalar passes; the input that makes it fail is named by the shape:
// - the borrow is not reported (ZeroMinusOne, OneWordBelowZero):
//   // mutant: GpuBigIntScalarKernels.cu.cs:ScalarSubCarryKernel `topCarry == 0u` -> `topCarry != 0u`
// - the words of a wider result above the difference are cleared by one block only (the result 2048 + words wide):
//   // mutant: GpuBigIntScalarKernels.cu.cs:ScalarSubCarryKernel `i = numWords + (tile * bDim) + tid;` -> `i = numWords + tid;`
// - the +1 of the two's complement is not carried into tile 0 (every shape):
//   // mutant: GpuBigIntScalarKernels.cu.cs:ScalarSubCarryKernel `ScanTileSummaries(summary, tileCount, true, false, chain)` -> `ScanTileSummaries(summary, tileCount, false, false, chain)`

/// <summary>The scalar subtraction as two passes over the whole grid, on the GPU.</summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class GpuBigIntScalarSubtractGridWideTests : IDisposable
{
    private readonly GpuTestWorkspace _testWorkspace;

    public GpuBigIntScalarSubtractGridWideTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(1 << 16, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose() => _testWorkspace.Dispose();

    public static TheoryData<int> TileWidths() => new() { 32, 96, 2048 };

    [Theory]
    [MemberData(nameof(TileWidths))]
    [Scenario(TestScenario.Boundary)]
    public void Sub_ShapesAcrossTileBoundaries_FollowBigInteger(int tileWords)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 0, tileWords);
        var calls = 0;
        foreach (var (name, value, words, scalar) in Shapes(tileWords))
        {
            foreach (var resultWords in new[] { words, words + 1, words + tileWords })
            {
                calls++;
                var label = $"{name} result {resultWords} words, tile {tileWords}";
                using var a = WideCases.Operand(Workspace, value, words);
                using var result = GridWideCases.Filled(Workspace, resultWords);

                GpuBigIntMath.Sub(a, scalar, result);

                var difference = value - scalar;
                var expected = difference.Sign < 0
                    ? new GridWideOutcome(null, "the difference is below zero")
                    : new GridWideOutcome(GridWideCases.Limbs(difference, resultWords), null);
                GridWideCases.AssertOutcome(Workspace, label, expected, result);
            }
        }

        AssertEveryCallRanGridWide(calls);
    }

    [Theory]
    [MemberData(nameof(TileWidths))]
    [Scenario(TestScenario.Boundary)]
    public void Sub_ResultIsTheOperand_FollowsBigInteger(int tileWords)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 0, tileWords);
        var calls = 0;
        foreach (var (name, value, words, scalar) in Shapes(tileWords))
        {
            if (value < scalar)
            {
                continue;
            }

            calls++;
            using var a = WideCases.Operand(Workspace, value, words);

            GpuBigIntMath.Sub(a, scalar, a);

            Assert.True(GridWideCases.Limbs(value - scalar, words).AsSpan().SequenceEqual(a.ToHostArray()),
                $"{name} in place, tile {tileWords}");
        }

        Workspace.ThrowIfDeviceErrors();
        AssertEveryCallRanGridWide(calls);
    }

    // The tests are worth nothing when the one-block kernel ran: every call of the test took the two passes
    private void AssertEveryCallRanGridWide(int calls)
    {
        Assert.Equal(calls, Workspace.ScalarSubtractLaunches.GridWideRuns);
        Assert.Equal(0, Workspace.ScalarSubtractLaunches.SingleBlockRuns);
    }

    private static IEnumerable<(string Name, BigInteger Value, int Words, uint Scalar)> Shapes(int w)
    {
        var rnd = new Random(15485863 + w);
        var n3 = 3 * w;
        var n3p = (3 * w) + 1;
        var ones = (Func<int, BigInteger>)(words => WideCases.AllOnes(32 * words));
        var pow = (Func<int, BigInteger>)(words => BigInteger.One << (32 * words));

        yield return ("BorrowThroughEveryTile", pow(n3p), n3p + 1, 1u);
        yield return ("BorrowEndsAtTileBoundary", pow(w), n3, 1u);
        yield return ("BorrowEndsOneWordBefore", pow(w - 1), n3, 1u);
        yield return ("BorrowEndsOneWordAfter", pow(w + 1), n3, 1u);
        yield return ("BorrowEndsAtTheSecondBoundary", pow(2 * w), n3, 1u);
        yield return ("ZeroMinusOne", 0, n3, 1u);
        yield return ("ZeroMinusZero", 0, n3, 0u);
        yield return ("AllOnesMinusMax", ones(n3p), n3p, uint.MaxValue);
        yield return ("RandomMinusZero", GridWideCases.Random(rnd, n3 + 5), n3 + 5, 0u);
        yield return ("RandomMinusItsLowWord", WithLowWord(GridWideCases.Random(rnd, n3p), 0x9E3779B9u), n3p,
            0x9E3779B9u);
        yield return ("LowWordBelowTheScalar", WithLowWord(pow(w) + pow(w - 1), 5u), n3, 6u);
        yield return ("LowWordBelowTheScalarBorrowsAcrossTiles", WithLowWord(pow(2 * w + 1), 5u), n3, 6u);
        yield return ("DenseMinusMax", GridWideCases.Dense(rnd, n3p), n3p, uint.MaxValue);
        yield return ("OneTile", GridWideCases.Random(rnd, w), w, 0x7F4A7C15u);
        yield return ("OneTilePlusOneWord", GridWideCases.Random(rnd, w + 1), w + 1, 0x7F4A7C15u);
        yield return ("OneWord", 5, 1, 3u);
        yield return ("OneWordBelowZero", 3, 1, 5u);
    }

    private static BigInteger WithLowWord(BigInteger value, uint word) =>
        (value - (value & uint.MaxValue)) + word;
}
