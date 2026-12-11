namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

[SkipSnapshotConsistency("Tested in separate suites or WIP")]
[ExcludeFromCodeCoverage]
public static partial class GpuBigIntSqrtKernels
{
    // Dummy kernel to force the generator to emit the DualNtt struct definition before we use it
    [GpuDeviceFunction]
    private static void ForceEmitDualNttForSqrt(DualNtt args)
    {
    }

    /// <summary>
    ///Newton-Raphson Mega Kernel (Inverse Sqrt)
    /// </summary>
    [GpuKernel(Cooperative = true)]
    public static void InverseSqrtNewtonRaphsonMegaKernel(NewtonRaphsonContext core)
    {
        var dims = core.Dimensions;
        var ops = core.Operands;
        var iterScratch = core.Workspace.Iteration;
        var nttScratch = core.Workspace.NttScratch;
        uint[] xSquared = Gpu.NotNull(iterScratch.XSquared);
        uint[] axSquared = Gpu.NotNull(iterScratch.AxSquared);
        uint[] nextXUnshifted = Gpu.NotNull(iterScratch.NextXUnshifted);
        var n = dims.NumberOfWords;

        // The carry chunk of every product is one block of threads: ExecuteResolveNttCarriesBlocked gives each thread
        // of a block one word of a chunk, so a chunk smaller than the block overlaps the blocks and corrupts products
        // longer than one chunk. The host picks a warp-multiple block size <= 1024 from
        // CooperativeBlockSize.DefaultCandidates ([1024, 768, 512, 256]) and sizes the block-carry buffer to match.
        int chunkSize = BlockDimension.X;

        // Kept2 holds â = T(targetOperand), invariant across all iterations and the final correction.
        // Kept1 holds x̂ = T(resultBuffer), updated once per iteration and reused for x*x and x*diff (and a*x).
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, ops.TargetOperand, n, nttScratch.Kept2);

        // main loop
        for (int i = 0; i < dims.Iterations; i++)
        {
            // 1. x̂ = T(resultBuffer), xSquared = x * x
            GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(
                core, ops.ResultBuffer, n + dims.MarginWords, nttScratch.Kept1);
            GpuBigIntDivRemKernels.ExecuteNttMultiplyKept32(
                core, nttScratch.Kept1, nttScratch.Kept1, xSquared, 2 * n + 2 * dims.MarginWords, chunkSize);

            // 2. axSquared = a * xSquared
            GpuBigIntDivRemKernels.ExecuteNttMultiplyByKept32(
                core, xSquared, 2 * n + 2 * dims.MarginWords, nttScratch.Kept2, axSquared,
                3 * n + 2 * dims.MarginWords, chunkSize);

            // 3. diff = constant3 - axSquared (block-parallel subtraction on block 0)
            int subWords = 3 * n + 2 * dims.MarginWords;
            GpuBigIntKernels.DeviceAddSubAlignedParallel(Gpu.NotNull(ops.Constant3), subWords, axSquared, subWords,
                iterScratch.Diff, subWords, 0, 0, -1, true);
            Gpu.SyncGrid();

            // 4. nextXUnshifted = x * diff
            GpuBigIntDivRemKernels.ExecuteNttMultiplyByKept32(
                core, iterScratch.Diff, 3 * n + 2 * dims.MarginWords, nttScratch.Kept1, nextXUnshifted,
                4 * n + 3 * dims.MarginWords, chunkSize);

            // 5. resultBuffer = nextXUnshifted >> (2 * n * 32 + 2 * marginBits + 1)
            GpuBigIntDivRemKernels.ShiftRightIntoResult(
                nextXUnshifted, 4 * n + 3 * dims.MarginWords, ops.ResultBuffer, n + dims.MarginWords,
                2 * n * 32 + 2 * dims.MarginBits + 1);
        }

        // The approximate contract stops here; every thread reads the same flag, so all take the same branch.
        if (dims.SkipsFloorCorrection)
        {
            return;
        }

        CorrectInverseSqrtFinal(core, chunkSize);
    }

    /// <summary>The words of the header of the level table of <see cref="InverseSqrtLadderMegaKernel"/>.</summary>
    internal const int LadderHeaderWords = 16;

    /// <summary>The words of one level in the level table of <see cref="InverseSqrtLadderMegaKernel"/>.</summary>
    internal const int LadderLevelWords = 16;

    /// <summary>The header word of the level table that holds the number of levels.</summary>
    internal const int LadderLevelCountWord = 0;

    /// <summary>The header word of the level table that holds the shift of the result.</summary>
    internal const int LadderOutShiftWord = 1;

    /// <summary>The header word of the level table that holds the flags.</summary>
    internal const int LadderFlagsWord = 2;

    /// <summary>The flag that turns on the check of the residual and of its scaled value at every level.</summary>
    internal const uint LadderCheckResidualFlag = 1u;

    /// <summary>
    /// The inverse square root by precision doubling: every level <c>p</c> of the table in
    /// <see cref="NewtonRaphsonContext.LadderLevels"/> takes <c>Y_q</c> of the level below to <c>Y'</c> of <c>p</c>
    /// words, with the products at the transform length of the level, from level
    /// <see cref="DimensionContext.LadderFirstLevel"/> up to <see cref="DimensionContext.LadderLevelEnd"/>; the launch
    /// that ends at the last level writes the result. It computes the approximation of the cooperative kernel
    /// <see cref="InverseSqrtNewtonRaphsonMegaKernel"/> when the floor correction is skipped, within one unit below
    /// the floor.
    /// </summary>
    /// <remarks>
    /// Level <c>i</c> reads <c>Y_q</c> from <c>NextXUnshifted</c> (even <c>i</c>) or <c>NextXShifted</c> (odd) and
    /// writes <c>Y'</c> to the other one, so that two launches that split the levels hand over without a copy. A level
    /// is the 15 products and shifts of the derivation: <c>T(Y_q)</c> once for the square and for <c>Y_q * D</c>,
    /// <c>S * A_k</c>, <c>R = 2^OneBit - A_k * S</c>, <c>D</c>, <c>Y_q * D</c>, <c>dY</c> and <c>Y'</c>.
    /// </remarks>
    [GpuKernel(Cooperative = true)]
    public static void InverseSqrtLadderMegaKernel(NewtonRaphsonContext core)
    {
        var dims = core.Dimensions;
        var ops = core.Operands;
        var iterScratch = core.Workspace.Iteration;
        uint[] levels = Gpu.NotNull(core.LadderLevels);
        uint[]? trace = core.LadderTrace;
        uint[] y0 = Gpu.NotNull(iterScratch.NextXUnshifted);
        uint[] y1 = Gpu.NotNull(iterScratch.NextXShifted);
        int levelCount = (int)levels[LadderLevelCountWord];
        bool checksResidual = (levels[LadderFlagsWord] & LadderCheckResidualFlag) != 0u;
        int traceOffset = dims.LadderTraceOffset;

        // The carry chunk of every product is one block of threads, as in InverseSqrtNewtonRaphsonMegaKernel.
        int chunkSize = BlockDimension.X;

        if (trace != null && dims.LadderFirstLevel == 0 && BlockIndex.X == 0 && ThreadIndex.X < 2)
        {
            trace[ThreadIndex.X] = y0[ThreadIndex.X];
        }

        for (int level = dims.LadderFirstLevel; level < dims.LadderLevelEnd; level++)
        {
            LadderLevelRow row = ReadLadderLevel(levels, level);
            uint[] yIn = (level & 1) == 0 ? y0 : y1;
            uint[] yOut = (level & 1) == 0 ? y1 : y0;

            ExecuteLadderLevel(core, row, yIn, yOut, checksResidual, chunkSize);
            WriteLadderTrace(trace, yOut, row.P, traceOffset);
            traceOffset += row.P;
        }

        // Every thread reads the same count, so all take the same branch.
        if (dims.LadderLevelEnd == levelCount)
        {
            int lastWords = (int)levels[LadderHeaderWords + (levelCount - 1) * LadderLevelWords];
            uint[] yLast = (levelCount & 1) == 0 ? y0 : y1;
            GpuBigIntDivRemKernels.ShiftRightIntoResult(yLast, lastWords, ops.ResultBuffer,
                dims.NumberOfWords + dims.MarginWords, (int)levels[LadderOutShiftWord]);
        }
    }

    // The row of a level of the table, with the transform length it runs at
    [GpuDeviceFunction]
    private static LadderLevelRow ReadLadderLevel(uint[] levels, int level)
    {
        int row = LadderHeaderWords + level * LadderLevelWords;
        var result = new LadderLevelRow
        {
            P = (int)levels[row],
            Q = (int)levels[row + 1],
            Dw = (int)levels[row + 2],
            AWords = (int)levels[row + 3],
            AFirstWord = (int)levels[row + 4],
            SFirstWord = (int)levels[row + 5],
            OneBit = (int)levels[row + 11],
            DShiftBits = (int)levels[row + 12],
            DyShiftBits = (int)levels[row + 13]
        };
        result.Length.Length = (int)levels[row + 6];
        result.Length.TwiddleShift = (int)levels[row + 7];
        result.Length.InverseLength1 = levels[row + 8];
        result.Length.InverseLength2 = levels[row + 9];
        result.Length.InverseLength3 = levels[row + 10];
        return result;
    }

    // One level: Y' of p words from yIn of q words
    [GpuDeviceFunction]
    private static void ExecuteLadderLevel(NewtonRaphsonContext core, LadderLevelRow row, uint[] yIn, uint[] yOut,
        bool checksResidual, int chunkSize)
    {
        var ops = core.Operands;
        var iterScratch = core.Workspace.Iteration;
        var nttScratch = core.Workspace.NttScratch;
        uint[] wide = Gpu.NotNull(iterScratch.AxSquared);
        uint[] diff = iterScratch.Diff;
        uint[] small = Gpu.NotNull(iterScratch.XSquared);
        var length = row.Length;
        int p = row.P;
        int q = row.Q;
        int dw = row.Dw;
        int aWords = row.AWords;
        int oneBit = row.OneBit;
        int productWords = p + 1 + aWords;

        // T(Y_q) serves the square here and Y_q * D below; the square Y_q^2 goes to wide.
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, length, yIn, 0, q, nttScratch.Kept1);
        GpuBigIntDivRemKernels.ExecuteNttPointwiseResidues(
            core, length.Length, nttScratch.Kept1, nttScratch.Kept1, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttResiduesToWords32(
            core, length, nttScratch.Product, wide, 2 * q, chunkSize);

        // A_k changes with the level, so it is transformed again; S is the p + 1 words of the square from
        // sFirstWord, and the product S * A_k replaces the square in wide.
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(
            core, length, ops.TargetOperand, row.AFirstWord, aWords, nttScratch.Kept2);
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(
            core, length, wide, row.SFirstWord, p + 1, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttPointwiseResidues(
            core, length.Length, nttScratch.Product, nttScratch.Kept2, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttResiduesToWords32(
            core, length, nttScratch.Product, wide, productWords, chunkSize);

        // R = 2^oneBit - A_k * S
        Gpu.GridStrideLoop(productWords, i =>
        {
            diff[i] = i == (oneBit >> 5) ? 1u << (oneBit & 31) : 0u;
        });
        Gpu.SyncGrid();
        GpuBigIntKernels.DeviceAddSubAlignedParallel(diff, productWords, wide, productWords, diff,
            productWords, 0, 0, -1, true);
        Gpu.SyncGrid();

        if (checksResidual && BlockIndex.X == 0)
        {
            ReportLadderResidualOutOfRange(diff, productWords, aWords + dw, Gpu.NotNull(core.CorrectionStatus));
        }

        // D = floor(R / 2^dShiftBits), then dY = floor(Y_q * D / 2^dyShiftBits), which replaces D
        GpuBigIntDivRemKernels.ShiftRightIntoResult(diff, productWords, small, dw, row.DShiftBits);
        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, length, small, 0, dw, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttPointwiseResidues(
            core, length.Length, nttScratch.Product, nttScratch.Kept1, nttScratch.Product);
        GpuBigIntDivRemKernels.ExecuteNttResiduesToWords32(
            core, length, nttScratch.Product, wide, q + dw, chunkSize);
        GpuBigIntDivRemKernels.ShiftRightIntoResult(wide, q + dw, small, dw, row.DyShiftBits);

        // Y' = Y_q * 2^(32 (p - q)) + dY - 1
        GpuBigIntKernels.DeviceAddSubAlignedParallel(small, dw, yIn, q, yOut, p, q - p, 0, 1, true);
        Gpu.SingleThread(() => GpuBigIntDivRemKernels.AddSmallSigned(yOut, p, -1));
        Gpu.SyncGrid();
    }

    // Copies the p words of the level to the trace at its offset, when a trace is asked for
    [GpuDeviceFunction]
    private static void WriteLadderTrace(uint[]? trace, uint[] yOut, int p, int traceOffset)
    {
        if (trace != null && BlockIndex.X == 0)
        {
            for (int idx = ThreadIndex.X; idx < p; idx += BlockDimension.X)
            {
                trace[traceOffset + idx] = yOut[idx];
            }
        }
    }

    // R is at most 2^(32 (a + dw) + 6) - 1 when D = floor(R / 2^(32 a + 28)) fits dw words with 22 bits to spare, and
    // never negative (a negative R sets the top words): any other word of R is reported as an out-of-range residual.
    [GpuDeviceFunction]
    internal static void ReportLadderResidualOutOfRange(uint[] residual, int residualWords, int windowEnd,
        uint[] status)
    {
        for (int idx = windowEnd + ThreadIndex.X; idx < residualWords; idx += BlockDimension.X)
        {
            uint word = residual[idx];
            bool tooWide = idx == windowEnd ? (word >> 6) != 0u : word != 0u;
            if (tooWide)
            {
                Gpu.AtomicAdd(ref status[0], 1u);
                status[1] = GpuBigIntDivRemKernels.InverseSqrtLadderResidualOutOfRange;
            }
        }
    }

    // Final correction to x = floor(2^B / sqrt(a)) with B = (n + marginWords) * 32, the largest x with
    // a * x^2 <= 2^(2B): s = 2^(2B) - a * x^2 is updated by a * (2x -/+ 1) per step, so only additions follow the
    // three products below.
    [GpuDeviceFunction]
    private static void CorrectInverseSqrtFinal(NewtonRaphsonContext core, int chunkSize)
    {
        var dims = core.Dimensions;
        var ops = core.Operands;
        var iterScratch = core.Workspace.Iteration;
        var nttScratch = core.Workspace.NttScratch;
        uint[] xSquared = Gpu.NotNull(iterScratch.XSquared);
        uint[] axSquared = Gpu.NotNull(iterScratch.AxSquared);
        uint[] nextXUnshifted = Gpu.NotNull(iterScratch.NextXUnshifted);
        var n = dims.NumberOfWords;
        var xWords = n + dims.MarginWords;
        var squareWords = 2 * xWords;
        var slackWords = 3 * n + 2 * dims.MarginWords;
        var axWords = 2 * n + dims.MarginWords;

        GpuBigIntDivRemKernels.ExecuteNttTransformOperand32(core, ops.ResultBuffer, xWords, nttScratch.Kept1);
        GpuBigIntDivRemKernels.ExecuteNttMultiplyKept32(
            core, nttScratch.Kept1, nttScratch.Kept1, xSquared, squareWords, chunkSize);
        GpuBigIntDivRemKernels.ExecuteNttMultiplyByKept32(
            core, xSquared, squareWords, nttScratch.Kept2, axSquared, slackWords, chunkSize);
        GpuBigIntDivRemKernels.ExecuteNttMultiplyKept32(
            core, nttScratch.Kept1, nttScratch.Kept2, nextXUnshifted, axWords, chunkSize);

        // s = 2^(2B) - a * x^2, with 2^(2B) (bit 0 of word 2 * xWords) written into Diff first.
        Gpu.GridStrideLoop(slackWords, idx =>
        {
            iterScratch.Diff[idx] = idx == squareWords ? 1u : 0u;
        });
        Gpu.SyncGrid();
        GpuBigIntKernels.DeviceAddSubAlignedParallel(iterScratch.Diff, slackWords, axSquared, slackWords,
            iterScratch.Diff, slackWords, 0, 0, -1, true);

        var delta = CorrectInverseSqrtSlack(iterScratch.Diff, nextXUnshifted, ops.TargetOperand,
            Gpu.NotNull(iterScratch.NextXShifted), slackWords, axWords, n, 1000, Gpu.NotNull(core.CorrectionStatus),
            GpuBigIntDivRemKernels.InverseSqrtCorrectionFailed);
        Gpu.SingleThread(() => GpuBigIntDivRemKernels.AddSmallSigned(ops.ResultBuffer, xWords, delta));
    }

    /// <summary>
    /// Moves an integer square root estimate <c>r</c> of <c>a</c> to <c>floor(sqrt(a))</c>, one step at a time, by
    /// updating the slack <c>s = a - r^2</c>: <c>r</c> is the floor exactly when <c>0 &lt;= s &lt; 2r + 1</c>.
    /// </summary>
    /// <param name="operand">The operand <c>a</c> (<paramref name="operandWords"/> words).</param>
    /// <param name="rootSquared">The square <c>r^2</c> of the estimate (<paramref name="operandWords"/> words).</param>
    /// <param name="root">The estimate <c>r</c> (<paramref name="rootWords"/> words), corrected in place.</param>
    /// <param name="slack">Scratch for the signed slack <c>s</c> (two's complement over <c>operandWords + 1</c> words).</param>
    /// <param name="trial">Scratch for the slack of <c>r + 1</c> (<c>operandWords + 1</c> words).</param>
    /// <param name="operandWords">The word count of <paramref name="operand"/> and <paramref name="rootSquared"/>.</param>
    /// <param name="rootWords">The word count of <paramref name="root"/>; <c>2r + 1</c> must fit in
    /// <c>operandWords + 1</c> words.</param>
    /// <param name="maxSteps">The upper bound on the number of steps.</param>
    /// <param name="status">The correction status words; thread 0 adds 1 to <c>status[0]</c> and writes
    /// <see cref="GpuBigIntDivRemKernels.SqrtCorrectionFailed"/> to <c>status[1]</c> when <c>r</c> is not confirmed within
    /// <paramref name="maxSteps"/> steps.</param>
    /// <remarks>
    /// Launched with one block; runs on the stream without a host synchronization. Stepping down (<c>s &lt; 0</c>):
    /// <c>s += 2r - 1</c>, <c>r -= 1</c>. Stepping up: <c>s -= 2r + 1</c>, <c>r += 1</c>, kept only while the new slack
    /// is non-negative. Every thread reads the same sign words after a barrier and takes the same branches.
    /// </remarks>
    [GpuKernel]
    public static void SqrtFloorCorrectionKernel([GpuReadOnly] uint[] operand, [GpuReadOnly] uint[] rootSquared,
        uint[] root, uint[] slack, uint[] trial, int operandWords, int rootWords, int maxSteps, uint[] status)
    {
        // Launched with one block; any other block would race on the same words.
        if (BlockIndex.X != 0)
        {
            return;
        }

        var slackWords = operandWords + 1;

        // s = a - r^2.
        GpuBigIntKernels.DeviceAddSubAlignedParallel(operand, operandWords, rootSquared, operandWords, slack,
            slackWords, 0, 0, -1, true);

        var converged = false;

        // At most maxSteps moves; the pass after the last move only checks, so an r exactly maxSteps steps away is still
        // confirmed.
        for (int step = 0; step <= maxSteps; step++)
        {
            var negative = (slack[slackWords - 1] & 0x80000000u) != 0;
            Gpu.SyncThreads();

            if (negative)
            {
                if (step == maxSteps)
                {
                    break;
                }

                // r^2 > a: r -> r - 1, s += 2r - 1. Reading root with word shift -1 and bit shift 31 gives 2r.
                GpuBigIntKernels.DeviceAddSubAlignedParallel(slack, slackWords, root, rootWords, slack, slackWords, -1,
                    31, 1, true);
                Gpu.SingleThread(() =>
                {
                    GpuBigIntDivRemKernels.AddSmallSigned(slack, slackWords, -1);
                    GpuBigIntDivRemKernels.AddSmallSigned(root, rootWords, -1);
                });
                Gpu.SyncThreads();
                continue;
            }

            // Slack of r + 1: s - 2r - 1.
            GpuBigIntKernels.DeviceAddSubAlignedParallel(slack, slackWords, root, rootWords, trial, slackWords, -1, 31,
                -1, true);
            Gpu.SingleThread(() => GpuBigIntDivRemKernels.AddSmallSigned(trial, slackWords, -1));
            Gpu.SyncThreads();
            var trialNegative = (trial[slackWords - 1] & 0x80000000u) != 0;
            Gpu.SyncThreads();

            if (trialNegative || step == maxSteps)
            {
                converged = trialNegative;
                break;
            }

            for (var idx = ThreadIndex.X; idx < slackWords; idx += BlockDimension.X)
            {
                slack[idx] = trial[idx];
            }

            Gpu.SingleThread(() => GpuBigIntDivRemKernels.AddSmallSigned(root, rootWords, 1));
            Gpu.SyncThreads();
        }

        if (!converged && ThreadIndex.X == 0)
        {
            // status[0] counts the failures (it only grows) and status[1] keeps the code of the last one.
            Gpu.AtomicAdd(ref status[0], 1u);
            status[1] = GpuBigIntDivRemKernels.SqrtCorrectionFailed;
        }
    }

    /// <summary>
    /// Moves an inverse square root <c>x</c> to the largest value with <c>a * x^2 &lt;= 2^(2B)</c>, one step at a time,
    /// by updating the slack <c>s = 2^(2B) - a * x^2</c> and the product <c>a * x</c>.
    /// </summary>
    /// <param name="slack">The signed slack <c>s</c> (two's complement over <paramref name="slackWords"/> words).</param>
    /// <param name="ax">The product <c>a * x</c> (<paramref name="axWords"/> words), updated with each step.</param>
    /// <param name="operand">The operand <c>a</c> (<paramref name="operandWords"/> words).</param>
    /// <param name="trial">Scratch for the slack of <c>x + 1</c> (<paramref name="slackWords"/> words).</param>
    /// <param name="slackWords">The word count of <paramref name="slack"/> and <paramref name="trial"/>.</param>
    /// <param name="axWords">The word count of <paramref name="ax"/>.</param>
    /// <param name="operandWords">The word count of <paramref name="operand"/>.</param>
    /// <param name="maxSteps">The upper bound on the number of steps.</param>
    /// <param name="status">The correction status words; thread 0 adds 1 to <c>status[0]</c> and writes
    /// <paramref name="failureCode"/> to <c>status[1]</c> when <c>x</c> is not confirmed within
    /// <paramref name="maxSteps"/> steps.</param>
    /// <param name="failureCode">The status code that names the failed operation.</param>
    /// <returns>The number of steps to add to <c>x</c>.</returns>
    /// <remarks>
    /// Runs on block 0 only (the other blocks return 0 at once); all threads of block 0 read the same sign words after a
    /// barrier and take the same branches. Stepping down: <c>s += 2ax - a</c>, <c>ax -= a</c>. Stepping up:
    /// <c>s -= 2ax + a</c>, <c>ax += a</c>, kept only while the new slack is non-negative.
    /// </remarks>
    [GpuDeviceFunction]
    public static int CorrectInverseSqrtSlack(uint[] slack, uint[] ax, [GpuReadOnly] uint[] operand, uint[] trial,
        int slackWords, int axWords, int operandWords, int maxSteps, uint[] status, uint failureCode)
    {
        if (BlockIndex.X != 0)
        {
            return 0;
        }

        int delta = 0;
        bool converged = false;

        // At most maxSteps moves; the pass after the last move only checks, so an x exactly maxSteps steps away is still
        // confirmed.
        for (int step = 0; step <= maxSteps; step++)
        {
            var negative = (slack[slackWords - 1] & 0x80000000u) != 0;
            Gpu.SyncThreads();

            if (negative)
            {
                if (step == maxSteps)
                {
                    break;
                }

                // a * x^2 > 2^(2B): x -> x - 1. Reading ax with word shift -1 and bit shift 31 gives 2 * ax.
                GpuBigIntKernels.DeviceAddSubAlignedParallel(slack, slackWords, ax, axWords, slack, slackWords, -1, 31,
                    1, true);
                GpuBigIntKernels.DeviceAddSubAlignedParallel(slack, slackWords, operand, operandWords, slack,
                    slackWords, 0, 0, -1, true);
                GpuBigIntKernels.DeviceAddSubAlignedParallel(ax, axWords, operand, operandWords, ax, axWords, 0, 0, -1,
                    true);
                delta--;
                continue;
            }

            // Slack of x + 1: s - 2ax - a.
            GpuBigIntKernels.DeviceAddSubAlignedParallel(slack, slackWords, ax, axWords, trial, slackWords, -1, 31, -1,
                true);
            GpuBigIntKernels.DeviceAddSubAlignedParallel(trial, slackWords, operand, operandWords, trial, slackWords,
                0, 0, -1, true);
            var trialNegative = (trial[slackWords - 1] & 0x80000000u) != 0;
            Gpu.SyncThreads();

            if (trialNegative || step == maxSteps)
            {
                converged = trialNegative;
                break;
            }

            for (int idx = ThreadIndex.X; idx < slackWords; idx += BlockDimension.X)
            {
                slack[idx] = trial[idx];
            }

            Gpu.SyncThreads();
            GpuBigIntKernels.DeviceAddSubAlignedParallel(ax, axWords, operand, operandWords, ax, axWords, 0, 0, 1,
                true);
            delta++;
        }

        if (!converged && ThreadIndex.X == 0)
        {
            // status[0] counts the failures (it only grows) and status[1] keeps the code of the last one.
            Gpu.AtomicAdd(ref status[0], 1u);
            status[1] = failureCode;
        }

        return delta;
    }
}
