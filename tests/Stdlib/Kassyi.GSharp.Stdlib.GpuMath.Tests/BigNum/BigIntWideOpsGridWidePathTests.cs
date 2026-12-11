#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Which path an addition or subtraction takes, read from the launch counts of the workspace:
// - up to the word count of the threshold the one-block kernel runs, above it the two passes over the grid, for the
//   word count of the sum (the widest of the operands and the result), not of one operand;
// - the tile count of the two passes is ceil(words / tileWords);
// - the scalar subtraction and ModuloMode follow the same threshold;
// - without an override the threshold is GridWideAddSubtract.DefaultMinWords and the tile has DefaultTileWords words.

/// <summary>The choice between the one-block kernel and the two passes over the grid.</summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class BigIntWideOpsGridWidePathTests : IDisposable
{
    private readonly GpuTestWorkspace _testWorkspace;

    public BigIntWideOpsGridWidePathTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(1 << 16, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose() => _testWorkspace.Dispose();

    // The threshold is 100 words and the tile 32 words: 99 and 100 words stay in one block, 101 words are 4 tiles
    // (the last one has 5 words), 128 words are 4 tiles exactly, 129 words are 5 tiles
    public static TheoryData<int, int, int, int> Widths() => new()
    {
        { 99, 99, 99, 0 },
        { 100, 100, 100, 0 },
        { 101, 101, 101, 4 },
        { 128, 128, 128, 4 },
        { 129, 129, 129, 5 },
        { 5, 5, 101, 4 },
        { 101, 3, 5, 4 },
        { 1, 100, 1, 0 },
        { 1, 101, 1, 4 },
    };

    [Theory]
    [MemberData(nameof(Widths))]
    [Scenario(TestScenario.Boundary)]
    public void AddSubtract_AroundTheThreshold_PicksThePathByTheWidestWordCount(int aWords, int bWords,
        int resultWords, int tiles)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 100, tileWords: 32);
        using var a = WideCases.Operand(Workspace, 1, aWords);
        using var b = WideCases.Operand(Workspace, 1, bWords);
        using var result = new GpuBigUInt(Workspace, resultWords);

        BigIntWideOps.AddSubtract(a, b, result, subtract: false);
        BigIntWideOps.AddSubtractModulo(a, b, result, subtract: true);

        Assert.Equal(tiles == 0 ? 2 : 0, Workspace.AddSubtractLaunches.SingleBlockRuns);
        Assert.Equal(tiles == 0 ? 0 : 2, Workspace.AddSubtractLaunches.GridWideRuns);
        if (tiles != 0)
        {
            Assert.Equal(tiles, Workspace.AddSubtractLaunches.LastTileCount);
        }

        var scalar = Workspace.ScalarSubtractLaunches;
        Assert.Equal(0, scalar.GridWideRuns + scalar.SingleBlockRuns);
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(101, 4)]
    [Scenario(TestScenario.Boundary)]
    public void ScalarSubtract_AroundTheThreshold_PicksThePathByTheOperandWords(int words, int tiles)
    {
        using var scope = new GridWideAddSubtractScope(minWords: 100, tileWords: 32);
        using var a = WideCases.Operand(Workspace, BigInteger.One << (32 * (words - 1)), words);
        using var result = new GpuBigUInt(Workspace, words + 1);

        GpuBigIntMath.Sub(a, 1u, result);

        Assert.Equal(tiles == 0 ? 1 : 0, Workspace.ScalarSubtractLaunches.SingleBlockRuns);
        Assert.Equal(tiles == 0 ? 0 : 1, Workspace.ScalarSubtractLaunches.GridWideRuns);
        if (tiles != 0)
        {
            Assert.Equal(tiles, Workspace.ScalarSubtractLaunches.LastTileCount);
        }

        Assert.Equal(0, Workspace.AddSubtractLaunches.GridWideRuns + Workspace.AddSubtractLaunches.SingleBlockRuns);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AddSubtract_WithoutOverrides_UsesTheDefaultThresholdAndTile()
    {
        Assert.Null(GridWideAddSubtract.MinWordsOverride);
        Assert.Null(GridWideAddSubtract.TileWordsOverride);
        var min = GridWideAddSubtract.DefaultMinWords;
        using var one = WideCases.Operand(Workspace, 1, 1);
        using var atTheThreshold = new GpuBigUInt(Workspace, min);
        using var aboveTheThreshold = new GpuBigUInt(Workspace, min + 1);

        BigIntWideOps.AddSubtract(atTheThreshold, one, atTheThreshold, subtract: false);
        Assert.Equal(1, Workspace.AddSubtractLaunches.SingleBlockRuns);
        Assert.Equal(0, Workspace.AddSubtractLaunches.GridWideRuns);

        BigIntWideOps.AddSubtract(aboveTheThreshold, one, aboveTheThreshold, subtract: false);
        Assert.Equal(1, Workspace.AddSubtractLaunches.GridWideRuns);
        Assert.Equal((min + GridWideAddSubtract.DefaultTileWords) / GridWideAddSubtract.DefaultTileWords,
            Workspace.AddSubtractLaunches.LastTileCount);
        Workspace.ThrowIfDeviceErrors();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-32)]
    [InlineData(33)]
    [InlineData(100)]
    [InlineData(GridWideAddSubtract.MaxTileWords + 32)]
    [InlineData(2_147_483_616)]
    [Scenario(TestScenario.SadPath)]
    public void TileWordsOverride_NotAPositiveMultipleOf32_IsRejected(int words) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => GridWideAddSubtract.TileWordsOverride = words);
}
