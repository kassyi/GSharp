#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;
using Xunit.Abstractions;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The precision-doubling inverse square root kernel against the <see cref="BigInteger"/> model of its levels: every
/// level word by word from an injected seed, the result of the real seed against the Newton-Raphson kernel, the
/// shapes of its one or two launches, the check of the residual, and the routing of the flag.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
public class InverseSqrtLadderKernelTests(ITestOutputHelper output)
{
    /// <summary>
    /// The operand words <c>h</c> and margin words <c>m</c> of the injected-seed check: <c>h</c> from 1 to 32 and
    /// <c>m</c> from 0, 2 and <c>ceil((h - 1) / 2)</c> (the margin <c>SqrtFloor</c> uses for a root of <c>h - 1</c>
    /// words).
    /// </summary>
    public static TheoryData<int, int> InjectedSeedShapes()
    {
        var data = new TheoryData<int, int>();
        foreach (var h in Enumerable.Range(1, 32))
        {
            foreach (var m in new[] { 0, 2, h / 2 }.Distinct())
            {
                data.Add(h, m);
            }
        }

        return data;
    }

    /// <summary>
    /// The shapes of the real-seed check: the shapes of the break at 1024 points (one launch, one launch ending
    /// exactly at 1024 points, one level above with an odd and an even count of levels below, two levels above with an
    /// odd and an even count) and the margin of <c>SqrtFloor</c> for 2 to 32 words and for 640.
    /// </summary>
    public static TheoryData<int, int> RealSeedShapes()
    {
        var data = new TheoryData<int, int>
        {
            { 255, 128 },
            { 511, 255 },
            { 512, 256 },
            { 700, 350 },
            { 1022, 0 },
            { 1100, 550 },
            { 2046, 0 },
            { 640, 320 },
        };
        foreach (var h in Enumerable.Range(2, 31))
        {
            data.Add(h, h / 2);
        }

        return data;
    }

    // The words of value from firstWord on, count words
    private static BigInteger Words(BigInteger value, int firstWord, int count) =>
        (value >> (32 * firstWord)) & ((BigInteger.One << (32 * count)) - 1);

    private static BigInteger AllOnes(int words) => (BigInteger.One << (32 * words)) - 1;

    // The index of the first level longer than maxLength, or the level count
    private static int FirstLevelAbove(InverseSqrtLadderSchedule schedule, int maxLength)
    {
        var levels = schedule.Levels.ToArray();
        var index = Array.FindIndex(levels, level => level.Length > maxLength);
        return index < 0 ? levels.Length : index;
    }

    // The operands the model is run on: the extremes of the range, an exact square and random values
    private static List<(string Name, BigInteger Value)> KernelOperands(int operandWords, Random random, bool wide)
    {
        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        var root = GpuBigIntSqrtTests.FloorSqrt(BigInteger.One << (32 * operandWords - 1))
            + InverseSqrtLadderReference.RandomBelow(random, 0, BigInteger.One << (16 * operandWords - 8));
        var operands = new List<(string, BigInteger)>
        {
            ("all ones", high - 1),
            ("power of four", low),
            ("random", InverseSqrtLadderReference.RandomBelow(random, low, high)),
        };
        if (!wide)
        {
            operands.Add(("top bit only", high >> 1));
            operands.Add(("exact square", root * root));
        }

        return operands.Where(o => o.Item2 >= low && o.Item2 < high).ToList();
    }

    /// <summary>Sets the overrides of the ladder for one test and puts them back afterwards.</summary>
    private sealed class LadderOverrides : IDisposable
    {
        private readonly int? _minWords = CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride;
        private readonly int? _singleBlockLength =
            CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride;
        private readonly bool? _check = CooperativeMegaKernelLauncher.InverseSqrtLadderCheckOverride;
        private readonly GpuBigUInt? _trace = CooperativeMegaKernelLauncher.InverseSqrtLadderTraceOverride;

        public LadderOverrides(int? minWords, int? singleBlockLength = null, bool? check = true,
            GpuBigUInt? trace = null)
        {
            CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride = minWords;
            CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride = singleBlockLength;
            CooperativeMegaKernelLauncher.InverseSqrtLadderCheckOverride = check;
            CooperativeMegaKernelLauncher.InverseSqrtLadderTraceOverride = trace;
        }

        public void Dispose()
        {
            CooperativeMegaKernelLauncher.InverseSqrtLadderMinWordsOverride = _minWords;
            CooperativeMegaKernelLauncher.InverseSqrtLadderSingleBlockMaxLengthOverride = _singleBlockLength;
            CooperativeMegaKernelLauncher.InverseSqrtLadderCheckOverride = _check;
            CooperativeMegaKernelLauncher.InverseSqrtLadderTraceOverride = _trace;
        }
    }

    // The shapes of the launches of the last ladder run: the first launch is one block over the levels up to
    // firstFullLevel, the second the shape of the widest level over the rest, or none when every level is in the first
    private static void AssertLaunchShapes(GpuWorkspace workspace, InverseSqrtLadderSchedule schedule,
        int singleBlockMaxLength, string where)
    {
        var levels = schedule.Levels.ToArray();
        var firstFull = FirstLevelAbove(schedule, singleBlockMaxLength);
        var shapes = workspace.LastInverseSqrtLadderLaunchShapes;

        var singleBlock = shapes.SingleBlock;
        var singleBlockLength = levels[firstFull - 1].Length;
        Assert.True(singleBlock.GridDim == 1, $"{where}: the first launch has {singleBlock.GridDim} blocks");

        // Up to 1024 points a thread owns at most two points of a pass; the two-pass transforms above that length
        // loop over the rows of the block, and the result of the run is what shows they are right
        if (singleBlockLength <= 1024)
        {
            Assert.True(singleBlockLength <= 2 * singleBlock.BlockDim,
                $"{where}: {singleBlockLength} points do not fit 2 x {singleBlock.BlockDim} threads");
        }

        Assert.Equal(CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(singleBlockLength),
            singleBlock.SharedMemBytes);

        if (firstFull == levels.Length)
        {
            Assert.True(shapes.Full is null, $"{where}: a second launch although every level fits one block");
            return;
        }

        var topLength = levels[^1].Length;
        var full = shapes.Full ?? throw new InvalidOperationException($"{where}: no second launch");
        Assert.Equal(CooperativeMegaKernelLauncher.ComputeClampedGridDim(3, topLength, full.BlockDim,
            workspace.DeviceSmCount), full.GridDim);
        Assert.Equal(CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(topLength),
            full.SharedMemBytes);
    }

    // Whether a row of length points runs in the packed layout (the rows of the three columns share a batch) in a block
    // of blockDim threads that holds one row per column: rows per batch is at least 2
    private static bool IsPackedRow(int length, int blockDim) =>
        blockDim >> (int.Log2(length) - 1) >= 2;

    // The ladder run on the injected seeds: the trace of every level equals the model's, word by word, the result
    // equals the model's, the status is clear, the trace has no overrun, and the launches have the expected shapes.
    // mutant: BigNum/Kernels/GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel
    //         `GpuBigIntDivRemKernels.AddSmallSigned(yOut, p, -1)` -> `AddSmallSigned(yOut, p, 0)` (the trace of
    //         level 0 is the model's plus 1 in every row; X = 2^(32h-2) with the seed 2^63 gives the model's x as well)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel `row.SFirstWord, p + 1, nttScratch.Product` ->
    //         `0, p + 1, nttScratch.Product` (level 0 in every row)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel `row.DShiftBits);` of the shift into small ->
    //         `row.DShiftBits + 1);`
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel the transform of A_k
    //         `ExecuteNttTransformOperand32( core, length, ops.TargetOperand, row.AFirstWord, aWords,
    //         nttScratch.Kept2)`
    //         run only at the first level of a launch (level 1 at h = 1, and h = 6 with m = 0; equivalent at h = 2
    //         and 3)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel the inverse of S * A_k
    //         `nttScratch.Product, wide, productWords, chunkSize` at the length of the table, without the level
    //         (h = 6 with m = 0 has a top length of 16 against 8 at level 0; equivalent at h = 2 and 3)
    // mutant: GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel `uint[] yIn = (level & 1) == 0 ? y0 : y1`
    //         -> `? y1 : y0` (the seed echo and the contract, every row)
    // mutant: GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel `uint[] yLast = (levelCount & 1) == 0 ? y0 : y1`
    //         -> `? y1 : y0` (the result only, one of the two parities of the level count)
    // mutant: GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel `(int)levels[LadderOutShiftWord]` -> `- 1`
    //         (the result doubles, every row)
    // mutant: CooperativeMegaKernelLauncher.cs:InverseSqrtLadderMega the second launch's
    //         `LadderTraceOffset = plan.FullTraceOffset` -> `2` (the trace of the levels of the first launch is
    //         overwritten, the result is right; run with the single-block length 8)
    // mutant: CooperativeMegaKernelLauncher.cs:InverseSqrtLadderMega the second launch's
    //         `LadderFirstLevel = plan.FirstFullLevel` -> `+ 1` and `- 1` (a level is skipped, a level runs twice;
    //         run with the single-block length 8)
    // input: h = 1 .. 32, every margin, the single-block length null and 8
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(InjectedSeedShapes))]
    public void InverseSqrtLadder_InjectedSeed_EveryLevelMatchesTheModel(int operandWords, int marginWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var traceWords = 2 + schedule.Levels.ToArray().Sum(level => level.P);
        var random = new Random(4001 + 31 * operandWords + marginWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        // The provider of the process: its twiddle tables belong to the CUDA context and are reused by transform length
        IGpuAdvancedMathProvider handler = GSharpKernelProvider.Instance.KernelAdvancedMath;

        foreach (var (operandName, operand) in KernelOperands(operandWords, random, wide: false))
        {
            var seeds = InverseSqrtLadderReference.Seeds(operand, operandWords)
                .Where(seed => seed.Name is "exact" or "worst");
            foreach (var (seedName, seed) in seeds)
            {
                var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
                foreach (int? singleBlockLength in new int?[] { null, 8 })
                {
                    var where = $"h={operandWords} m={marginWords} {operandName} seed {seedName} "
                        + $"single-block length {singleBlockLength}";
                    using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
                    using var result = new GpuBigUInt(workspace, operandWords + marginWords);
                    using var trace = GpuBigUInt.FromBigInteger(workspace, AllOnes(traceWords + 4), traceWords + 4);
                    using var scope = new LadderOverrides(null, singleBlockLength, check: true, trace);
                    var runsBefore = workspace.InverseSqrtLadderRuns;

                    var ran = handler.TryApproximateInverseSqrtLadderMega(
                        workspace, operandBuffer, result, marginWords, seed);

                    // Reading the result throws if a check of a level reported
                    var x = result.ToBigInteger();
                    var traceValue = trace.ToBigInteger();
                    Assert.True(ran, $"{where}: the provider ran no ladder");
                    Assert.Equal(runsBefore + 1, workspace.InverseSqrtLadderRuns);
                    Assert.True(Words(traceValue, 0, 2) == seed, $"{where}: the seed echo");
                    Assert.True(traceValue >> (32 * traceWords) == AllOnes(4), $"{where}: the trace overran");
                    var offset = 2;
                    for (var i = 0; i < schedule.LevelCount; i++)
                    {
                        var p = schedule.Levels[i].P;
                        var y = Words(traceValue, offset, p);
                        Assert.True(y == model.Levels[i].Y, $"{where}: Y of level {i} (p={p}) differs from the model");
                        Assert.True((y >> (32 * p - 1)).IsZero, $"{where}: Y of level {i} has its top bit set");
                        offset += p;
                    }

                    Assert.True(x == model.X, $"{where}: x differs from the model");
                    AssertLaunchShapes(workspace, schedule, singleBlockLength ?? 1024, where);
                }
            }
        }
    }

    // The real seed: the result of the ladder equals the model run from the seed of SqrtFloor, is at most 1 below the
    // floor and within 16 of the result of the Newton-Raphson kernel, and each call is one ladder run. The break
    // shapes pin the number of the launches and the parity of the levels of the first launch; h = 511 puts the top of
    // the ladder at exactly 1024 points.
    // mutant: CooperativeMegaKernelLauncher.cs:FirstLevelAbove `levels[i].Length > maxLength` -> `>= maxLength`
    //         (h = 511: the first launch has 8 levels and a second launch appears; the values are the same)
    // mutant: GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel `(level & 1) == 0 ? y0 : y1` ->
    //         `((level - dims.LadderFirstLevel) & 1) == 0 ? y0 : y1` (an odd count of levels in the first launch:
    //         h = 512, 1022; equal for 700 and 1100)
    // mutant: CooperativeMegaKernelLauncher.cs:PlanLadderLaunches `smCount: 1` removed from the first launch (three
    //         blocks: the shape assertion only, the values are the same)
    // mutant: CooperativeMegaKernelLauncher.cs:InverseSqrtLadderMega the two launches in the other order
    // mutant: GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel `dims.LadderLevelEnd == levelCount` ->
    //         `dims.LadderLevelEnd != levelCount` (the first launch writes the result, the second does not)
    // mutant: GpuBigIntDivRemKernels.NttProduct.cu.cs:ExecuteNttPointwiseResidues the `Gpu.SyncGrid();` removed (a
    //         race among the warps of a block: this test is red in about one run of three, so the deterministic
    //         catcher is NttLevelProductTests.LevelProduct_ThreadsArriveLate_MatchesBigIntegerProduct, whose threads
    //         sleep before the product, with the row of 256 points over a table of 4096 and 512 threads)
    // mutant: GpuBigIntDivRemKernels.NttProduct32.cu.cs:ExecuteNttTransformOperand32 the `Gpu.SyncGrid();` after the
    //         unpack removed (red in every run)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel the grid sync after the update of Y
    //         `AddSmallSigned(yOut, p, -1)); Gpu.SyncGrid();` removed (red in every run, in the shapes that have a
    //         second launch)
    // mutant (equivalent): GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel `dims.LadderLevelEnd == levelCount`
    //         -> `levelCount > 0` (the first launch writes the result too, and the second launch of the same stream
    //         overwrites every word of it; with one launch the two conditions are the same)
    // input: the shapes of the break at 1024 points and h = 2 .. 32, 640
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(RealSeedShapes))]
    public void InverseSqrtLadder_RealSeed_MatchesTheModelAndTheNewtonKernel(int operandWords, int marginWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(5003 + operandWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        var lengths = schedule.Levels.ToArray().Select(level => level.Length).ToArray();
        var firstFull = FirstLevelAbove(schedule, 1024);

        foreach (var (operandName, operand) in KernelOperands(operandWords, random, wide: operandWords > 40))
        {
            var where = $"h={operandWords} m={marginWords} {operandName}";
            var seed = InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords);
            var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
            using var ladder = new GpuBigUInt(workspace, operandWords + marginWords);
            using var newton = new GpuBigUInt(workspace, operandWords + marginWords);

            var laddersBefore = workspace.InverseSqrtLadderRuns;
            using (new LadderOverrides(minWords: 2))
            {
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, ladder, marginWords);
            }

            Assert.Equal(laddersBefore + 1, workspace.InverseSqrtLadderRuns);
            AssertLaunchShapes(workspace, schedule, 1024, where);
            using (new LadderOverrides(minWords: null))
            {
                var runsBefore = workspace.InverseSqrtLadderRuns;
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, newton, marginWords);
                Assert.Equal(runsBefore, workspace.InverseSqrtLadderRuns);
            }

            var x = ladder.ToBigInteger();
            var old = newton.ToBigInteger();
            var b = 32 * (operandWords + marginWords);
            Assert.True(x == model.X, $"{where}: x differs from the model");
            Assert.True(x * x * operand <= BigInteger.One << (2 * b), $"{where}: x is above the floor");
            Assert.True((x + 2) * (x + 2) * operand > BigInteger.One << (2 * b), $"{where}: x is 2 below the floor");
            Assert.True(old - x >= -16 && old - x <= 1, $"{where}: old - ladder = {old - x}");
            output.WriteLine($"{where}: old - ladder = {old - x}, levels {lengths.Length}, first full {firstFull}");
        }

        // The layouts of the one-block launch: the levels of the first launch hold rows of both the packed layout
        // and the column layout when the ladder has levels above 256 points
        var singleBlockShape = workspace.LastInverseSqrtLadderLaunchShapes.SingleBlock;
        var firstLaunchLengths = lengths.Take(firstFull).ToArray();
        if (firstLaunchLengths.Max() >= 512)
        {
            Assert.Contains(firstLaunchLengths, length => IsPackedRow(length, (int)singleBlockShape.BlockDim));
        }
    }

    // The levels above 1024 points in one block: the two-pass transforms of a 2048 and a 4096 point level run with a
    // grid of one block and give the model's result.
    // mutant: GpuBigIntNttKernels.cu.cs:ExecuteForwardNtt the grid sync after the second pass
    //         `ExecuteNttSharedRow(argsRow2); Gpu.SyncGrid();` removed
    //         (the 2048 and 4096 point levels in one block)
    // input: h = 1100, m = 550 and h = 2046, m = 0 with the single-block length 2048 and 4096
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1100, 550, 2048)]
    [InlineData(1100, 550, 4096)]
    [InlineData(2046, 0, 2048)]
    [InlineData(2046, 0, 4096)]
    public void InverseSqrtLadder_RaisedSingleBlockLength_MatchesTheModel(int operandWords, int marginWords,
        int singleBlockLength)
    {
        CudaCapability.EnsureGpuAvailable();
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(6007 + operandWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);

        foreach (var (operandName, operand) in KernelOperands(operandWords, random, wide: true))
        {
            var where = $"h={operandWords} m={marginWords} {operandName} single-block length {singleBlockLength}";
            var seed = InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords);
            var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
            using var ladder = new GpuBigUInt(workspace, operandWords + marginWords);

            using (new LadderOverrides(minWords: 2, singleBlockLength))
            {
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, ladder, marginWords);
            }

            Assert.True(ladder.ToBigInteger() == model.X, $"{where}: x differs from the model");
            AssertLaunchShapes(workspace, schedule, singleBlockLength, where);
            var firstFull = FirstLevelAbove(schedule, singleBlockLength);
            Assert.True(schedule.Levels[firstFull - 1].Length > 1024, $"{where}: no level above 1024 in one block");
        }
    }

    // The residual check: a seed above Y*(2) makes R of the first level negative, a seed 2^40 below makes D too wide
    // (the word of R at the window end is 0x7f, above the 6 low bits it may use); each is reported at the next read of
    // the stream. A seed at the edge of the contract, 2^34 below, reports nothing and the stream reads. A seed 2^39
    // below passes the first level (the word is 0x3f) and breaks the second one (D is too wide, the word is 0xc000), so
    // only a check that runs at every level of the loop reports it. The model says which level breaks first, and the
    // message of the exception names the ladder kernel, not the Newton-Raphson correction.
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel the call of ReportLadderResidualOutOfRange removed
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel `checksResidual && BlockIndex.X == 0` ->
    //         `checksResidual && BlockIndex.X == 0 && row.P == 2` (the check of the first level only: the row of
    //         2^39 reads)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ExecuteLadderLevel `checksResidual && BlockIndex.X == 0` ->
    //         `false && BlockIndex.X == 0` (no row reports)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange
    //         `idx == windowEnd ? (word >> 6) != 0u : word != 0u` -> `idx == windowEnd ? false : word != 0u`
    //         (the negative seed still fires, the wide D does not)
    // mutant: GpuBigIntSqrtKernels.cu.cs:ReportLadderResidualOutOfRange `(word >> 6) != 0u` -> `(word >> 5) != 0u`
    //         (the row of 2^34 reports: the word of its second level is 0x30; LadderResidualCheckTests pins the bound
    //         on built words)
    // mutant: GpuCorrectionStatus.cs:Describe `"GpuBigIntDivRem.ApproximateInverseSqrt (InverseSqrtLadderMegaKernel): a
    //         residual out of range"` -> `"GpuBigIntDivRem.InverseSqrt (InverseSqrtMega)"` (the Newton diagnostic)
    // input: h = 8, m = 4, the seeds Y*(2) + 2^34, Y*(2) - 2^40, Y*(2) - 2^39 and Y*(2) - 2^34
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(34, 1, 0, "R is negative")]
    [InlineData(40, -1, 0, "D is too wide")]
    [InlineData(39, -1, 1, "D is too wide at the second level only")]
    [InlineData(34, -1, -1, "the seed is at the edge of the contract")]
    public void InverseSqrtLadder_SeedAtTheContractBound_ReportsOnlyOutsideIt(int distanceBits, int direction,
        int firstBrokenLevel, string breaks)
    {
        CudaCapability.EnsureGpuAvailable();
        const int OperandWords = 8;
        const int MarginWords = 4;
        var schedule = InverseSqrtLadderSchedule.Build(OperandWords, MarginWords);
        var operand = (BigInteger.One << (32 * OperandWords)) - 12345;
        var seed = InverseSqrtLadderReference.SeedTarget(operand, OperandWords)
            + direction * (BigInteger.One << distanceBits);

        // The model, which keeps going on a broken level, says which level breaks first
        var levels = InverseSqrtLadderReference.Run(operand, schedule, seed).Levels;
        var modelFirstBroken = levels.ToList().FindIndex(
            level => level.Residual.Sign < 0 || !InverseSqrtLadderReference.DFits(level));
        Assert.True(modelFirstBroken == firstBrokenLevel,
            $"the model's first broken level is {modelFirstBroken}, not {firstBrokenLevel}: {breaks}");

        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, OperandWords);
        using var result = new GpuBigUInt(workspace, OperandWords + MarginWords);
        using var scope = new LadderOverrides(null, check: true);
        // The provider of the process: its twiddle tables belong to the CUDA context and are reused by transform length
        IGpuAdvancedMathProvider handler = GSharpKernelProvider.Instance.KernelAdvancedMath;

        handler.TryApproximateInverseSqrtLadderMega(workspace, operandBuffer, result, MarginWords, seed);

        if (firstBrokenLevel >= 0)
        {
            var exception = Assert.Throws<InvalidOperationException>(() => result.ToBigInteger());
            Assert.Contains("InverseSqrtLadderMegaKernel", exception.Message);
        }
        else
        {
            Assert.True(result.ToBigInteger().Sign > 0, "the result of a seed inside the contract is read");
        }
    }

    // The flag: off by default, on from the word count it names, never for one word or a result buffer of another
    // size, never for an operand that is not normalized (bit length below 32n - 1), and never for the exact inverse
    // square root, which runs the Newton-Raphson kernel; each ladder call counts once.
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryApproximateInverseSqrtLadder `n < minWords` -> `n <= minWords`
    //         (the row with the word count equal to the flag)
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryApproximateInverseSqrtLadder
    //         `actualBits < 32 * n - 1` -> `actualBits < 32 * n - 2`
    //         (the operand of bit length 32n - 2)
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryApproximateInverseSqrtLadder `n < 2` removed (one word)
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void InverseSqrtLadder_FlagAndOperand_DecideWhichKernelRuns()
    {
        CudaCapability.EnsureGpuAvailable();
        const int OperandWords = 8;
        const int MarginWords = 4;
        var normalized = (BigInteger.One << (32 * OperandWords - 2)) + 977;
        var notNormalized = (BigInteger.One << (32 * OperandWords - 3)) + 977;
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        var oneWord = (BigInteger.One << 30) + 977;

        int Runs(int? minWords, BigInteger operand, int words, bool exact = false)
        {
            var before = workspace.InverseSqrtLadderRuns;
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, words);
            using var result = new GpuBigUInt(workspace, words + MarginWords);
            using var scope = new LadderOverrides(minWords);
            if (exact)
            {
                GpuBigIntDivRem.InverseSqrt(operandBuffer, result, MarginWords);
            }
            else
            {
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, result, MarginWords);
            }

            result.ToBigInteger();
            return workspace.InverseSqrtLadderRuns - before;
        }

        Assert.Equal(0, Runs(null, normalized, OperandWords));
        Assert.Equal(0, Runs(OperandWords + 1, normalized, OperandWords));
        Assert.Equal(1, Runs(OperandWords, normalized, OperandWords));
        Assert.Equal(1, Runs(1, normalized, OperandWords));
        Assert.Equal(0, Runs(2, notNormalized, OperandWords));
        Assert.Equal(0, Runs(1, oneWord, 1));
        Assert.Equal(0, Runs(2, normalized, OperandWords, exact: true));
    }

    // A result buffer of the wrong width goes to the Newton-Raphson path, which refuses it: the ladder never runs on it.
    // The control with the right width runs the ladder once.
    // mutant: GpuBigIntDivRem.Sqrt.cs:TryApproximateInverseSqrtLadder `result.NumWords != n + marginWords` removed
    //         (the ladder runs on the 13 words and nothing is thrown)
    // input: h = 8, m = 4, with the result of 13 words and, as the control, of 12 words
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void InverseSqrtLadder_ResultOfTheWrongWidth_IsRefusedWithoutRunningTheLadder()
    {
        CudaCapability.EnsureGpuAvailable();
        const int OperandWords = 8;
        const int MarginWords = 4;
        var operand = (BigInteger.One << (32 * OperandWords - 2)) + 977;
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, OperandWords);
        using var tooWide = new GpuBigUInt(workspace, OperandWords + MarginWords + 1);
        using var exact = new GpuBigUInt(workspace, OperandWords + MarginWords);
        using var scope = new LadderOverrides(minWords: 2);
        var runsBefore = workspace.InverseSqrtLadderRuns;

        Assert.Throws<ArgumentException>(
            () => GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, tooWide, MarginWords));
        Assert.Equal(runsBefore, workspace.InverseSqrtLadderRuns);

        GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, exact, MarginWords);
        Assert.True(exact.ToBigInteger().Sign > 0, "the result of the control is read");
        Assert.Equal(runsBefore + 1, workspace.InverseSqrtLadderRuns);
    }

    // Large operands, through the second launch's transposed and shifted transforms of the widest levels: the result
    // equals the model and the contract holds in its squared form, the Newton kernel within 16.
    // input: h = 5000, 20000, 33000 (a table of 131072 points) and 66000 (more than 131072 points: a shift above 0 in
    //        the transposed transforms)
    [SkippableTheory]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(5000)]
    [InlineData(20000)]
    [InlineData(33000)]
    [InlineData(66000)]
    public void InverseSqrtLadder_LargeOperand_MatchesTheModelAndTheNewtonKernel(int operandWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var marginWords = operandWords / 2;
        var schedule = InverseSqrtLadderSchedule.Build(operandWords, marginWords);
        var random = new Random(7001 + operandWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);

        var low = BigInteger.One << (32 * operandWords - 2);
        var high = BigInteger.One << (32 * operandWords);
        foreach (var (operandName, operand) in new[]
                 {
                     ("all ones", high - 1),
                     ("random", InverseSqrtLadderReference.RandomBelow(random, low, high)),
                 })
        {
            var where = $"h={operandWords} m={marginWords} {operandName}";
            var seed = InverseSqrtLadderSeedTests.ProductSeed(operand, operandWords);
            var model = InverseSqrtLadderReference.Run(operand, schedule, seed);
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, operandWords);
            using var ladder = new GpuBigUInt(workspace, operandWords + marginWords);
            using var newton = new GpuBigUInt(workspace, operandWords + marginWords);

            using (new LadderOverrides(minWords: 2))
            {
                GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, ladder, marginWords);
            }

            GpuBigIntDivRem.ApproximateInverseSqrt(operandBuffer, newton, marginWords);

            var x = ladder.ToBigInteger();
            var b = 32 * (operandWords + marginWords);
            Assert.True(x == model.X, $"{where}: x differs from the model");
            Assert.True(x * x * operand <= BigInteger.One << (2 * b), $"{where}: x is above the floor");
            Assert.True((x + 2) * (x + 2) * operand > BigInteger.One << (2 * b), $"{where}: x is 2 below the floor");
            var difference = newton.ToBigInteger() - x;
            Assert.True(difference >= -16 && difference <= 1, $"{where}: old - ladder = {difference}");
            Assert.True(schedule.Levels[^1].Length >= 131072 || operandWords < 33000,
                $"{where}: the top length is {schedule.Levels[^1].Length}");
        }
    }

    // The public result: SqrtFloor with the ladder forced on is the exact floor of the square root, from a root of
    // one word to 640, and takes the ladder, not the precision doubling.
    // mutant: GpuBigIntSqrtKernels.cu.cs:InverseSqrtLadderMegaKernel the result of the ladder shifted by one bit
    //         (`(int)levels[LadderOutShiftWord]` -> `... - 1`: x doubles and the floor is wrong)
    // input: roots of 1, 2, 3, 7, 31, 32, 33, 127 and 640 words, the extremes and a random operand
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(127)]
    [InlineData(640)]
    public void SqrtFloor_LadderForced_IsTheExactFloor(int rootWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(8009 + rootWords);
        var low = BigInteger.One << (64 * rootWords - 2);
        var high = BigInteger.One << (64 * rootWords);
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);
        Assert.True(rootWords <= workspace.SqrtPrecisionDoublingThresholdWords);

        foreach (var (name, operand) in new[]
                 {
                     ("all ones", high - 1),
                     ("power of four", low),
                     ("random", InverseSqrtLadderReference.RandomBelow(random, low, high)),
                 })
        {
            using var operandBuffer = GpuBigUInt.FromBigInteger(workspace, operand, 2 * rootWords);
            using var root = new GpuBigUInt(workspace, rootWords);
            var laddersBefore = workspace.InverseSqrtLadderRuns;
            var doublingBefore = workspace.InverseSqrtDoublingRuns;

            using (new LadderOverrides(minWords: 1))
            {
                GpuBigIntDivRem.SqrtFloor(operandBuffer, root);
            }

            Assert.True(root.ToBigInteger() == GpuBigIntSqrtTests.FloorSqrt(operand),
                $"root words {rootWords} {name}: not the floor");
            Assert.Equal(laddersBefore + 1, workspace.InverseSqrtLadderRuns);
            Assert.Equal(doublingBefore, workspace.InverseSqrtDoublingRuns);
        }
    }
}
