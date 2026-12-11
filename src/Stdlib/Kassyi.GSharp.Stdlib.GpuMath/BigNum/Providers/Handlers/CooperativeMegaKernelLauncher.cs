using System.Collections.Concurrent;
using OverrideCacheKey =
    (System.IntPtr Function, long ContextId, int Device, uint DynamicSharedMemBytes, long Generation);

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Resolves cooperative launch block sizes via <see cref="CooperativeLaunchOccupancy"/> and orchestrates the
/// NTT cooperative mega-kernel launches for <see cref="KernelAdvancedMathHandler"/>: three primes of 32-bit digits for
/// the inverse square root and the reciprocal, two primes of 16-bit digits for the modular exponentiation.
/// </summary>
internal static class CooperativeMegaKernelLauncher
{
    private const string InverseSqrtKernelName = "GpuBigIntSqrtKernels.InverseSqrtNewtonRaphsonMegaKernel";
    private const string InverseSqrtLadderKernelName = "GpuBigIntSqrtKernels.InverseSqrtLadderMegaKernel";
    private const string ReciprocalKernelName = "GpuBigIntDivRemKernels.ReciprocalNewtonRaphsonMegaKernel";
    internal const string ModPowKernelName = "GpuBigIntDivRemKernels.ModPowNttMegaKernel";

    private static readonly AsyncLocal<OverrideState?> s_candidateBlockSizesOverride = new();

    /// <summary>
    /// Gets or sets an optional candidate block size list used by tests and benchmarks to force or compare specific
    /// cooperative block sizes without touching the default occupancy cache.
    /// </summary>
    internal static int[]? CandidateBlockSizesOverride
    {
        get => s_candidateBlockSizesOverride.Value?.Candidates;
        set => s_candidateBlockSizesOverride.Value = value is null ? null : new OverrideState(value);
    }

    /// <summary>
    /// The longest transform, in points, of a level of the inverse square root ladder that the first launch runs in
    /// one block; the levels above it run on the grid of the widest level.
    /// </summary>
    internal const int InverseSqrtLadderSingleBlockMaxLength = GpuBigIntNttKernels.SharedRowMaxTransformLength;

    private static readonly AsyncLocal<int?> s_inverseSqrtLadderMinWordsOverride = new();
    private static readonly AsyncLocal<int?> s_inverseSqrtLadderSingleBlockMaxLengthOverride = new();
    private static readonly AsyncLocal<bool?> s_inverseSqrtLadderCheckOverride = new();
    private static readonly AsyncLocal<GpuBigUInt?> s_inverseSqrtLadderTraceOverride = new();

    /// <summary>
    /// Gets or sets the fewest operand words at which the approximate inverse square root runs the precision-doubling
    /// ladder instead of the Newton-Raphson iterations; null (the default) never runs it. An operand of one word
    /// never does either.
    /// </summary>
    internal static int? InverseSqrtLadderMinWordsOverride
    {
        get => s_inverseSqrtLadderMinWordsOverride.Value;
        set => s_inverseSqrtLadderMinWordsOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the longest transform, in points, that the first launch of the ladder runs in one block, for tests
    /// and measurements; null (the default) is <see cref="InverseSqrtLadderSingleBlockMaxLength"/>.
    /// </summary>
    internal static int? InverseSqrtLadderSingleBlockMaxLengthOverride
    {
        get => s_inverseSqrtLadderSingleBlockMaxLengthOverride.Value;
        set => s_inverseSqrtLadderSingleBlockMaxLengthOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets whether the ladder checks the residual of every level on the device; null (the default) checks in
    /// a Debug build only.
    /// </summary>
    internal static bool? InverseSqrtLadderCheckOverride
    {
        get => s_inverseSqrtLadderCheckOverride.Value;
        set => s_inverseSqrtLadderCheckOverride.Value = value;
    }

    /// <summary>
    /// Gets or sets the buffer that receives the seed (words 0 and 1) and then the <c>Y</c> of every level of the
    /// ladder, for tests; it needs <c>2 + sum of the level words</c> words. Null (the default) records nothing.
    /// </summary>
    internal static GpuBigUInt? InverseSqrtLadderTraceOverride
    {
        get => s_inverseSqrtLadderTraceOverride.Value;
        set => s_inverseSqrtLadderTraceOverride.Value = value;
    }

    /// <summary>
    /// The inverse square root of <paramref name="targetOperand"/> by the precision-doubling ladder: the result of
    /// the approximate Newton-Raphson kernel (never above <c>floor(2^B / sqrt(a))</c>, within
    /// <see cref="GpuBigIntDivRem.ApproximateInverseSqrtMaxError"/> below it), from the two-word
    /// <paramref name="seed"/>. The levels whose transforms fit <see cref="InverseSqrtLadderSingleBlockMaxLength"/>
    /// points run in one launch of one block, the others in a second launch of the widest level's shape, on the same
    /// stream with no wait between them.
    /// </summary>
    internal static void InverseSqrtLadderMega(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int marginWords,
        BigInteger seed)
    {
        var h = targetOperand.NumWords;
        var plan = PlanLadderLaunches(workspace, InverseSqrtLadderSchedule.Build(h, marginWords));
        var trace = InverseSqrtLadderTraceOverride;
        if (trace is { } traceBuffer && traceBuffer.NumWords < plan.TraceWords)
        {
            throw new ArgumentException(
                $"The ladder trace needs {plan.TraceWords} words for {plan.Schedule.LevelCount} levels, but the "
                + $"buffer has {traceBuffer.NumWords}.");
        }

        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, plan.MaxProductWords, plan.MaxProductWords,
            plan.CarryChunkSize, handler);
        plan.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords);

        var checksResidual = InverseSqrtLadderCheckOverride ?? IsDebugBuild;
        using var levelTable = CreateDeviceWords(
            workspace, InverseSqrtLadderTable.Create(plan.Schedule, buffers.TransformLength, checksResidual));
        using var scratch = InverseSqrtLadderScratch.Create(
            workspace, plan.MaxProductWords, plan.MaxDw, plan.Schedule.Levels[^1].P);
        WriteSeed(workspace, scratch.YEven, seed);

        var ctx = BuildSqrtContext(targetOperand, resultBuffer, null, h, marginWords, 32 * h, 0, buffers,
            scratch.ToSqrtScratch());
        ctx.CorrectionStatus = workspace.CorrectionStatusProxy;
        ctx.LadderLevels = levelTable.ToProxy();
        if (trace is { } tracePointer)
        {
            ctx.LadderTrace = tracePointer.ToProxy();
        }

        // The seed is words 0 and 1 of the trace, then the levels one after the other
        ctx.Dimensions.LadderFirstLevel = 0;
        ctx.Dimensions.LadderLevelEnd = plan.FirstFullLevel;
        ctx.Dimensions.LadderTraceOffset = 2;
        LaunchInverseSqrtLadderMegaKernel(workspace, in ctx, plan.SingleBlockShape);

        // The first launch may have reported a residual out of range: the next read must check the status even when the
        // submission of the second launch throws.
        workspace.CorrectionStatus?.MarkPending();

        if (plan.FullShape is { } fullLaunch)
        {
            ctx.Dimensions.LadderFirstLevel = plan.FirstFullLevel;
            ctx.Dimensions.LadderLevelEnd = plan.Schedule.LevelCount;
            ctx.Dimensions.LadderTraceOffset = plan.FullTraceOffset;
            LaunchInverseSqrtLadderMegaKernel(workspace, in ctx, fullLaunch);
            workspace.CorrectionStatus?.MarkPending();
        }

        workspace.RecordInverseSqrtLadderLaunchShapes(plan.SingleBlockShape, plan.FullShape);
        workspace.CountInverseSqrtLadder();
    }

    /// <summary>
    /// The launches of one ladder: the levels below the break run in one block, the others, if any, in the widest
    /// level's shape, with the sizes that the scratch of both needs.
    /// </summary>
    /// <param name="Schedule">The levels.</param>
    /// <param name="FirstFullLevel">The index of the first level of the second launch, or the level count when there
    /// is none.</param>
    /// <param name="SingleBlockShape">The shape of the first launch, of one block.</param>
    /// <param name="FullShape">The shape of the second launch, or null when the ladder ends below the break.</param>
    /// <param name="TraceWords">The words of a trace that holds the seed and every level.</param>
    /// <param name="FullTraceOffset">The trace word where the second launch writes its first level.</param>
    /// <param name="MaxProductWords">The words of the widest product.</param>
    /// <param name="MaxDw">The words of the widest correction.</param>
    internal sealed record LadderLaunchPlan(
        InverseSqrtLadderSchedule Schedule,
        int FirstFullLevel,
        LaunchShape SingleBlockShape,
        LaunchShape? FullShape,
        int TraceWords,
        int FullTraceOffset,
        int MaxProductWords,
        int MaxDw)
    {
        /// <summary>
        /// The kernel resolves carries in chunks of one launch block, so the smaller block sizes the block carries.
        /// </summary>
        public int CarryChunkSize => (int)(FullShape is { } full
            ? Math.Min(SingleBlockShape.BlockDim, full.BlockDim)
            : SingleBlockShape.BlockDim);

        /// <summary>
        /// Throws when the block carries of <paramref name="blockCarryWords"/> words are too small for the last
        /// product of either launch.
        /// </summary>
        public void ThrowIfBlockCarriesTooSmall(int blockCarryWords)
        {
            KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(
                blockCarryWords, ProductWords(Schedule.Levels[FirstFullLevel - 1]), (int)SingleBlockShape.BlockDim);
            if (FullShape is { } full)
            {
                KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(
                    blockCarryWords, MaxProductWords, (int)full.BlockDim);
            }
        }
    }

    // Splits the levels into the launch of one block and the launch of the widest shape, and sizes what both need
    internal static LadderLaunchPlan PlanLadderLaunches(GpuWorkspace workspace, InverseSqrtLadderSchedule schedule)
    {
        var levelCount = schedule.LevelCount;
        var singleBlockMaxLength = InverseSqrtLadderSingleBlockMaxLengthOverride
            ?? InverseSqrtLadderSingleBlockMaxLength;
        var firstFullLevel = FirstLevelAbove(schedule, singleBlockMaxLength);
        var maxProductWords = ProductWords(schedule.Levels[levelCount - 1]);

        // The seed is words 0 and 1 of the trace; the second launch starts after the levels of the first
        var maxDw = 0;
        var traceWords = 2;
        var fullTraceOffset = 2;
        for (var i = 0; i < levelCount; i++)
        {
            if (i == firstFullLevel)
            {
                fullTraceOffset = traceWords;
            }

            maxDw = Math.Max(maxDw, schedule.Levels[i].Dw);
            traceWords += schedule.Levels[i].P;
        }

        // Levels below the break take one block; a ladder that ends below it has one launch only
        var singleBlockShape = PrepareLaunchShape(
            workspace,
            NttWorkspaceBuffers.MegaKernelResidueCount32,
            ProductWords(schedule.Levels[firstFullLevel - 1]),
            static () => GpuBigIntSqrtKernels.ResolveInverseSqrtLadderMegaKernel(),
            InverseSqrtLadderKernelName,
            smCount: 1);
        var fullShape = firstFullLevel < levelCount
            ? PrepareLaunchShape(
                workspace,
                NttWorkspaceBuffers.MegaKernelResidueCount32,
                maxProductWords,
                static () => GpuBigIntSqrtKernels.ResolveInverseSqrtLadderMegaKernel(),
                InverseSqrtLadderKernelName)
            : (LaunchShape?)null;
        return new LadderLaunchPlan(
            schedule, firstFullLevel, singleBlockShape, fullShape, traceWords, fullTraceOffset, maxProductWords,
            maxDw);
    }

    private static bool IsDebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif

    // The words of the product A_k * S of a level, the widest product of the level
    private static int ProductWords(in InverseSqrtLadderLevel level) => level.P + 1 + level.AWords;

    // The index of the first level whose transform is longer than maxLength, or the level count when none is; the
    // schedule keeps the lengths from decreasing, so the levels before it are one launch. The first level must fit.
    private static int FirstLevelAbove(InverseSqrtLadderSchedule schedule, int maxLength)
    {
        var levels = schedule.Levels;
        var first = levels.Length;
        for (var i = 0; i < levels.Length; i++)
        {
            if (levels[i].Length > maxLength)
            {
                first = i;
                break;
            }
        }

        if (first == 0)
        {
            throw new InvalidOperationException(
                $"The first ladder level has a transform of {levels[0].Length} points, more than the {maxLength} of "
                + "a single block.");
        }

        return first;
    }

    // Uploads the host words into a device number of the same size
    private static GpuBigUInt CreateDeviceWords(GpuWorkspace workspace, uint[] words)
    {
        var device = new GpuBigUInt(workspace, words.Length);
        try
        {
            // No stream synchronization: see CreateBitRunConstant
            workspace.Provider.CopyHostToDevice(device.DevicePointer, words, words.Length, workspace.Stream);
        }
        catch
        {
            device.Dispose();
            throw;
        }

        return device;
    }

    // Writes the 2 words of the seed into the first words of y
    private static void WriteSeed(GpuWorkspace workspace, GpuBigUInt y, BigInteger seed)
    {
        var words = new uint[2];
        seed.WriteLimbs(words);
        workspace.Provider.CopyHostToDevice(y.DevicePointer, words, words.Length, workspace.Stream);
    }

    internal static void InverseSqrtMega(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int marginWords,
        int actualBits,
        int iterations,
        bool correctsToFloor)
    {
        var n = targetOperand.NumWords;
        var marginBits = marginWords * 32;
        var maxOutWords = InverseSqrtMegaProductWords(n, marginWords);

        var shape = PrepareLaunchShape(
            workspace,
            NttWorkspaceBuffers.MegaKernelResidueCount32,
            maxOutWords,
            static () => GpuBigIntSqrtKernels.ResolveInverseSqrtNewtonRaphsonMegaKernel(),
            InverseSqrtKernelName);

        // 3 * 2^(2B): bits 2B and 2B + 1.
        using var constant3 = CreateBitRunConstant(workspace, 3 * n + 2 * marginWords,
            lowestBit: 2 * n * 32 + 2 * marginBits, bitCount: 2);

        using var xSquared = new GpuBigUInt(workspace, 2 * n + 2 * marginWords);
        using var axSquared = new GpuBigUInt(workspace, 3 * n + 2 * marginWords);
        using var diff = new GpuBigUInt(workspace, 3 * n + 2 * marginWords);
        using var nextXUnshifted = new GpuBigUInt(workspace, 4 * n + 3 * marginWords);
        using var nextXShifted = new GpuBigUInt(workspace, 4 * n + 3 * marginWords);

        // The kernel resolves carries in chunks of one launch block, so the block size also sizes the block carries.
        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, maxOutWords, maxOutWords, (int)shape.BlockDim,
            handler);
        using var carryBuffer = workspace.RentTemp(2); // long array for carry

        KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords, maxOutWords,
            (int)shape.BlockDim);

        var ctx = BuildSqrtContext(targetOperand, resultBuffer, constant3, n, marginWords, actualBits, iterations,
            buffers, new SqrtScratch(xSquared, axSquared, diff, nextXUnshifted, nextXShifted, carryBuffer));
        ctx.CorrectionStatus = workspace.CorrectionStatusProxy;
        ctx.Dimensions.SkipsFloorCorrection = !correctsToFloor;

        LaunchInverseSqrtMegaKernel(
            workspace,
            in ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes);
        workspace.CorrectionStatus?.MarkPending();
    }

    internal static void ReciprocalMega(
        KernelAdvancedMathHandler handler,
        GpuWorkspace workspace,
        GpuBigUInt targetOperand,
        GpuBigUInt resultBuffer,
        int iterations,
        int targetBits)
    {
        var n = targetOperand.NumWords;
        var resultWords = (targetBits + 31) / 32;
        var maxOutWords = ReciprocalMegaProductWords(n, targetBits);

        var shape = PrepareLaunchShape(
            workspace,
            NttWorkspaceBuffers.MegaKernelResidueCount32,
            maxOutWords,
            static () => GpuBigIntDivRemKernels.ResolveReciprocalNewtonRaphsonMegaKernel(),
            ReciprocalKernelName);

        // 2^(targetBits + 1), at least as wide as the product so subtraction reads no word past the end.
        using var constant = CreateBitRunConstant(workspace, n + 2 * resultWords, lowestBit: targetBits + 1,
            bitCount: 1);

        using var currentProduct = new GpuBigUInt(workspace, n + resultWords);
        using var diff = new GpuBigUInt(workspace, n + resultWords);
        using var nextIter = new GpuBigUInt(workspace, n + 2 * resultWords);

        // The kernel resolves carries in chunks of one launch block, so the block size also sizes the block carries.
        using var buffers = new NttWorkspaceBuffers(
            workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, maxOutWords, maxOutWords, (int)shape.BlockDim,
            handler);
        using var carryBuffer = workspace.RentTemp(2);

        KernelAdvancedMathHandler.ThrowIfBlockCarriesTooSmall(buffers.BlockCarries.NumWords, maxOutWords,
            (int)shape.BlockDim);

        var ctx = BuildReciprocalContext(targetOperand, resultBuffer, constant, n, targetBits, iterations, buffers,
            currentProduct, diff, nextIter, carryBuffer);
        ctx.CorrectionStatus = workspace.CorrectionStatusProxy;

        LaunchReciprocalMegaKernel(
            workspace,
            in ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes);
        workspace.CorrectionStatus?.MarkPending();
    }

    /// <summary>
    /// Allocates a <paramref name="words"/>-word device number whose only set bits are the <paramref name="bitCount"/>
    /// bits from <paramref name="lowestBit"/> upward.
    /// </summary>
    private static GpuBigUInt CreateBitRunConstant(GpuWorkspace workspace, int words, int lowestBit, int bitCount)
    {
        var constant = new GpuBigUInt(workspace, words);
        var host = ArrayPool<uint>.Shared.Rent(words);
        try
        {
            Array.Clear(host, 0, words);
            for (var bit = lowestBit; bit < lowestBit + bitCount; bit++)
            {
                host[bit / 32] |= 1u << (bit % 32);
            }

            // No stream synchronization: a pageable host-to-device copy is staged before the call returns, so the
            // pooled host buffer may be returned immediately, and the kernels using the constant are ordered on the
            // same stream.
            workspace.Provider.CopyHostToDevice(constant.DevicePointer, host, words, workspace.Stream);
        }
        catch
        {
            constant.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(host);
        }

        return constant;
    }

    // The most threads a block can have on any CUDA device, and so the largest block size the launcher can choose.
    internal const int MaxThreadsPerBlock = 1024;

    internal static uint ComputeMegaKernelSharedMemoryBytes(int transformLength)
    {
        var grid = GpuBigIntNttKernels.CreateNttGridContext(transformLength);
        var maxL = Math.Max(grid.N1, grid.N2);

        // ExecuteNttSharedRow holds rowsPerBatch rows: at most 2 * blockDim points (one thread per butterfly), or one
        // longer row. Sized for the largest block, so that the size does not depend on the block size chosen after it.
        var rowWords = Math.Max(2 * MaxThreadsPerBlock, maxL);
        return (uint)((rowWords + (rowWords >> 5)) * 4 + 256);
    }

    /// <summary>
    /// The grid size of a mega-kernel whose passes transform <paramref name="residueCount"/> residue columns of
    /// <paramref name="transformLength"/> points together: one block per <paramref name="blockDim"/> points, at least
    /// one per column (so that every column has a block of its own to start from), and at most one per multiprocessor.
    /// </summary>
    internal static uint ComputeClampedGridDim(
        int residueCount, int transformLength, uint blockDim, int deviceSmCount)
    {
        var points = (long)residueCount * transformLength;
        var gridDim = (uint)((points + blockDim - 1) / blockDim);
        if (gridDim < (uint)residueCount)
        {
            gridDim = (uint)residueCount;
        }

        var maxResidentBlocks = (uint)deviceSmCount;
        return gridDim > maxResidentBlocks ? maxResidentBlocks : gridDim;
    }

    internal static bool TryGetCachedDefaultBlockSize(
        IntPtr hfunc,
        int deviceOrdinal,
        uint sharedMemBytes,
        out int blockSize) =>
        CooperativeLaunchOccupancy.TryGetCachedBlockSize(hfunc, deviceOrdinal, sharedMemBytes, out blockSize);

    /// <summary>
    /// Looks up the largest fitting block size that <see cref="ResolveCooperativeBlockDim"/> chose for the mega-kernel
    /// of <paramref name="residueCount"/> residue columns for a product of <paramref name="requiredLen"/> words under
    /// the current
    /// <see cref="CandidateBlockSizesOverride"/>. When the override lists several candidates,
    /// <see cref="ChooseBlockDim"/> may still launch a smaller one.
    /// </summary>
    internal static bool TryGetCachedOverrideBlockSize(
        GpuWorkspace workspace,
        Func<IntPtr> resolveFunction,
        int residueCount,
        int requiredLen,
        out int blockSize)
    {
        var state = s_candidateBlockSizesOverride.Value;
        if (state is null)
        {
            blockSize = 0;
            return false;
        }

        using var scope = new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle);
        var sharedMemBytes = ComputeMegaKernelSharedMemoryBytes(TransformLengthFor(residueCount, requiredLen));
        return state.BlockSizes.TryGetValue(OverrideKey(workspace, resolveFunction(), sharedMemBytes), out blockSize);
    }

    internal static uint ResolveCooperativeBlockDim(
        GpuWorkspace workspace,
        Func<IntPtr> resolveFunction,
        string kernelName,
        uint sharedMemBytes)
    {
        using var scope = new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle);
        var hfunc = resolveFunction();
        var overrideState = s_candidateBlockSizesOverride.Value;
        if (overrideState is null)
        {
            return (uint)CooperativeLaunchOccupancy.GetOrChooseBlockSize(
                hfunc,
                workspace.DeviceOrdinal,
                sharedMemBytes,
                kernelName);
        }

        var key = OverrideKey(workspace, hfunc, sharedMemBytes);
        if (overrideState.BlockSizes.TryGetValue(key, out var cached))
        {
            return (uint)cached;
        }

        var chosen = CooperativeLaunchOccupancy.ChooseBlockSize(
            hfunc,
            workspace.DeviceOrdinal,
            sharedMemBytes,
            kernelName,
            overrideState.Candidates);
        overrideState.BlockSizes.TryAdd(key, chosen);
        return (uint)chosen;
    }

    /// <summary>
    /// The override cache key. Call it inside the workspace's context scope: it reads the current context.
    /// </summary>
    private static OverrideCacheKey OverrideKey(GpuWorkspace workspace, IntPtr hfunc, uint sharedMemBytes) =>
        (hfunc, CudaModuleCache.CurrentContextId, workspace.DeviceOrdinal, sharedMemBytes, CudaModuleCache.Generation);

    /// <summary>
    /// The widest product of the inverse square root mega-kernel, in words, for an operand of
    /// <paramref name="numberOfWords"/> words and <paramref name="marginWords"/> margin words.
    /// </summary>
    internal static int InverseSqrtMegaProductWords(int numberOfWords, int marginWords) =>
        4 * numberOfWords + 3 * marginWords;

    /// <summary>
    /// The widest product of the reciprocal mega-kernel, in words, for an operand of
    /// <paramref name="numberOfWords"/> words and <paramref name="targetBits"/> target precision bits.
    /// </summary>
    internal static int ReciprocalMegaProductWords(int numberOfWords, int targetBits) =>
        numberOfWords + 2 * ((targetBits + 31) / 32);

    /// <summary>
    /// The Barrett reciprocal target precision, in bits, used by the modular exponentiation mega-kernel for a modulus
    /// of <paramref name="numberOfWords"/> words.
    /// </summary>
    internal static int ModPowMegaTargetBits(int numberOfWords) =>
        3 * numberOfWords * 32 + 512;

    /// <summary>
    /// The widest product of the modular exponentiation mega-kernel, in words, for a modulus of
    /// <paramref name="numberOfWords"/> words and a Barrett reciprocal scaled to <paramref name="targetBits"/> bits.
    /// </summary>
    internal static int ModPowMegaProductWords(int numberOfWords, int targetBits) =>
        2 * numberOfWords + (targetBits + 31) / 32;

    /// <summary>
    /// The widest product of the modular exponentiation mega-kernel, in words, for a modulus of
    /// <paramref name="numberOfWords"/> words at the default Barrett reciprocal precision.
    /// </summary>
    internal static int ModPowMegaProductWords(int numberOfWords) =>
        ModPowMegaProductWords(numberOfWords, ModPowMegaTargetBits(numberOfWords));

    /// <summary>
    /// The most words a product of a mega-kernel can have. Both transform lengths stop at this size, which is also
    /// what the exactness of the 32-bit digits needs: <c>MaxProductWords * (2^32 - 1)^2</c> is below the product of
    /// the three NTT primes, so every coefficient of a product of at most this many words is recovered exactly.
    /// </summary>
    internal const int MaxProductWords = 1 << 24;

    /// <summary>
    /// The transform length of a mega-kernel that transforms <paramref name="residueCount"/> residue columns, for a
    /// product of <paramref name="requiredLen"/> words: <see cref="TransformLengthFor16"/> for
    /// <see cref="NttWorkspaceBuffers.MegaKernelResidueCount16"/> (modular exponentiation) and
    /// <see cref="TransformLengthFor32"/> for <see cref="NttWorkspaceBuffers.MegaKernelResidueCount32"/> (inverse
    /// square root and reciprocal).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="residueCount"/> is neither of the two.</exception>
    /// <exception cref="ArgumentException">The product has more than <see cref="MaxProductWords"/> words.</exception>
    internal static int TransformLengthFor(int residueCount, int requiredLen) => residueCount switch
    {
        NttWorkspaceBuffers.MegaKernelResidueCount16 => TransformLengthFor16(requiredLen),
        NttWorkspaceBuffers.MegaKernelResidueCount32 => TransformLengthFor32(requiredLen),
        _ => throw new ArgumentOutOfRangeException(
            nameof(residueCount),
            residueCount,
            $"A mega-kernel transforms {NttWorkspaceBuffers.MegaKernelResidueCount16} or " +
            $"{NttWorkspaceBuffers.MegaKernelResidueCount32} residue columns.")
    };

    /// <summary>
    /// The transform length for a product of <paramref name="requiredLen"/> words of 16-bit digits over two primes
    /// (the modular exponentiation mega-kernel): the power of two that holds its <c>2 * requiredLen</c> coefficients.
    /// </summary>
    /// <exception cref="ArgumentException">The product has more than <see cref="MaxProductWords"/> words.</exception>
    internal static int TransformLengthFor16(int requiredLen)
    {
        if (requiredLen > MaxProductWords)
        {
            throw new ArgumentException(
                $"NTT transform length exceeds the maximum supported limit of 2^25 ({MaxProductWords * 2} " +
                "elements, up to 2^23 words per operand) due to the 2-adicity limit (25) of the NTT primes. " +
                $"Required convolution words: {requiredLen}.",
                nameof(requiredLen));
        }

        var m = 1;
        while (m < requiredLen * 2)
        {
            m *= 2;
        }

        return m;
    }

    /// <summary>
    /// The transform length for a product of <paramref name="requiredLen"/> words of 32-bit digits over three primes
    /// (the inverse square root and reciprocal mega-kernels): the smallest power of two that holds its
    /// <paramref name="requiredLen"/> coefficients, and at least 2 (a transform of one point has no stage, and the row
    /// function shifts by one less than the base-2 logarithm of the row length).
    /// </summary>
    /// <exception cref="ArgumentException">The product has more than <see cref="MaxProductWords"/> words.</exception>
    internal static int TransformLengthFor32(int requiredLen)
    {
        if (requiredLen > MaxProductWords)
        {
            throw new ArgumentException(
                $"NTT transform length exceeds the maximum supported limit of 2^24 ({MaxProductWords} elements, " +
                "32-bit digits over three primes) of the mega-kernel products. " +
                $"Required convolution words: {requiredLen}.",
                nameof(requiredLen));
        }

        var m = 2;
        while (m < requiredLen)
        {
            m *= 2;
        }

        return m;
    }

    /// <summary>
    /// The block size of a cooperative mega-kernel for a transform of <paramref name="transformLength"/> points: the
    /// smallest candidate, at most <paramref name="largestFitting"/>, with which every block still transforms its rows
    /// in one batch (<c>transformLength &lt;= 2 * deviceSmCount * candidate</c>), or <paramref name="largestFitting"/>.
    /// </summary>
    internal static uint ChooseBlockDim(int transformLength, int deviceSmCount, uint largestFitting,
        ReadOnlySpan<int> candidates)
    {
        var chosen = largestFitting;
        foreach (var candidate in candidates)
        {
            if (candidate < chosen && transformLength <= 2L * deviceSmCount * candidate)
            {
                chosen = (uint)candidate;
            }
        }

        return chosen;
    }

    /// <summary>
    /// Cooperative launch dimensions of a mega-kernel: threads per block, grid blocks, and dynamic shared memory
    /// bytes.
    /// </summary>
    internal readonly record struct LaunchShape(uint BlockDim, uint GridDim, uint SharedMemBytes);

    /// <summary>
    /// Computes the dynamic shared memory size, block size (via <see cref="ChooseBlockDim"/>), and clamped grid size
    /// for launching a mega-kernel of <paramref name="residueCount"/> residue columns on a product of
    /// <paramref name="requiredLen"/> words.
    /// </summary>
    internal static LaunchShape PrepareLaunchShape(
        GpuWorkspace workspace,
        int residueCount,
        int requiredLen,
        Func<IntPtr> resolveFunction,
        string kernelName,
        int? smCount = null)
    {
        var effectiveSmCount = smCount ?? workspace.DeviceSmCount;
        var transformLength = TransformLengthFor(residueCount, requiredLen);
        var sharedMemBytes = ComputeMegaKernelSharedMemoryBytes(transformLength);
        var largestFitting = ResolveCooperativeBlockDim(workspace, resolveFunction, kernelName, sharedMemBytes);
        var overrideCandidates = CandidateBlockSizesOverride;
        ReadOnlySpan<int> candidates = overrideCandidates is null
            ? CooperativeBlockSize.DefaultCandidates
            : overrideCandidates;

        // A pass runs the residue columns one after the other, so a block holds the rows of one column at a time: the
        // block size rule sees the points of one column (measured: the rule on the points of both columns is no
        // faster), and only the grid counts the columns, with at least one block for each.
        var blockDim = ChooseBlockDim(transformLength, effectiveSmCount, largestFitting, candidates);
        var gridDim = ComputeClampedGridDim(residueCount, transformLength, blockDim, effectiveSmCount);
        return new LaunchShape(blockDim, gridDim, sharedMemBytes);
    }

    private static GpuBigIntSqrtKernels.AotContexts.NewtonRaphson BuildSqrtContext(
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt? constant3,
        int n, int marginWords, int actualBits, int iterations,
        in NttWorkspaceBuffers buffers, in SqrtScratch scratch)
    {
        return new GpuBigIntSqrtKernels.AotContexts.NewtonRaphson
        {
            Operands = new GpuBigIntSqrtKernels.AotContexts.Operand
            {
                TargetOperand = targetOperand.ToProxy(),
                ResultBuffer = resultBuffer.ToProxy(),
                Constant3 = constant3 is { } constant ? constant.ToProxy() : default
            },
            Dimensions = new GpuBigIntSqrtKernels.AotContexts.Dimension
            {
                NumberOfWords = n,
                MarginWords = marginWords,
                ActualBits = actualBits,
                MarginBits = 32 * marginWords,
                Iterations = iterations
            },
            Ntt = new GpuBigIntSqrtKernels.AotContexts.Ntt
            {
                TransformLength = buffers.TransformLength,
                ResidueCount = buffers.ResidueCount,
                InverseLength1 = buffers.InverseLength1,
                InverseLength2 = buffers.InverseLength2,
                InverseLength3 = buffers.InverseLength3,
                TwiddleFactors = new GpuBigIntSqrtKernels.AotContexts.TwiddleFactor
                {
                    Forward = buffers.Twiddle.Forward,
                    Inverse = buffers.Twiddle.Inverse
                }
            },
            Workspace = new GpuBigIntSqrtKernels.AotContexts.WorkspaceState
            {
                Iteration = new GpuBigIntSqrtKernels.AotContexts.IterationScratch
                {
                    XSquared = scratch.XSquared.ToProxy(),
                    AxSquared = scratch.AxSquared.ToProxy(),
                    Diff = scratch.Diff.ToProxy(),
                    NextXUnshifted = scratch.NextXUnshifted.ToProxy(),
                    NextXShifted = scratch.NextXShifted.ToProxy()
                },
                NttScratch = buffers.ToSqrtScratch()
            },
            CarryBuffer = new GSharpArrayProxy(scratch.CarryBuffer.DevicePointer, scratch.CarryBuffer.NumWords / 2)
        };
    }

    private static GpuBigIntDivRemKernels.AotContexts.NewtonRaphson BuildReciprocalContext(
        GpuBigUInt targetOperand, GpuBigUInt resultBuffer, GpuBigUInt constant,
        int n, int targetBits, int iterations,
        in NttWorkspaceBuffers buffers, GpuBigUInt currentProduct, GpuBigUInt diff,
        GpuBigUInt nextIter, GpuBigUInt carryBuffer)
    {
        return new GpuBigIntDivRemKernels.AotContexts.NewtonRaphson
        {
            Operands = new GpuBigIntDivRemKernels.AotContexts.Operand
            {
                TargetOperand = targetOperand.ToProxy(),
                ResultBuffer = resultBuffer.ToProxy(),
                Constant = constant.ToProxy()
            },
            Dimensions = new GpuBigIntDivRemKernels.AotContexts.Dimension
            {
                NumberOfWords = n,
                TargetBits = targetBits,
                Iterations = iterations
            },
            Ntt = new GpuBigIntDivRemKernels.AotContexts.Ntt
            {
                TransformLength = buffers.TransformLength,
                ResidueCount = buffers.ResidueCount,
                InverseLength1 = buffers.InverseLength1,
                InverseLength2 = buffers.InverseLength2,
                InverseLength3 = buffers.InverseLength3,
                TwiddleFactors = new GpuBigIntDivRemKernels.AotContexts.TwiddleFactor
                {
                    Forward = buffers.Twiddle.Forward,
                    Inverse = buffers.Twiddle.Inverse
                }
            },
            Workspace = new GpuBigIntDivRemKernels.AotContexts.WorkspaceState
            {
                Iteration = new GpuBigIntDivRemKernels.AotContexts.IterationScratch
                {
                    CurrentProduct = currentProduct.ToProxy(),
                    Diff = diff.ToProxy(),
                    NextIter = nextIter.ToProxy()
                },
                NttScratch = buffers.ToDivRemScratch()
            },
            CarryBuffer = new GSharpArrayProxy(carryBuffer.DevicePointer, carryBuffer.NumWords / 2)
        };
    }

    // CUDA warps execute 32 threads in lockstep (at most 32 warps per 1024-thread block).
    internal const int WarpSize = 32;

    internal static void LaunchInverseSqrtMegaKernel(
        GpuWorkspace workspace,
        in GpuBigIntSqrtKernels.AotContexts.NewtonRaphson ctx,
        uint gridDimX,
        uint blockDimX,
        uint sharedMemBytes)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        workspace.RecordInverseSqrtMegaLaunchShape(blockDimX, gridDimX, sharedMemBytes);
        GpuBigIntSqrtKernels.LaunchInverseSqrtNewtonRaphsonMegaKernelPtr(
            ctx,
            gridDimX: gridDimX, blockDimX: blockDimX, sharedMemBytes: sharedMemBytes,
            hStream: workspace.Stream);
    }

    private static void LaunchInverseSqrtLadderMegaKernel(
        GpuWorkspace workspace,
        in GpuBigIntSqrtKernels.AotContexts.NewtonRaphson ctx,
        LaunchShape shape)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        GpuBigIntSqrtKernels.LaunchInverseSqrtLadderMegaKernelPtr(
            ctx,
            gridDimX: shape.GridDim, blockDimX: shape.BlockDim, sharedMemBytes: shape.SharedMemBytes,
            hStream: workspace.Stream);
    }

    internal static void LaunchReciprocalMegaKernel(
        GpuWorkspace workspace,
        in GpuBigIntDivRemKernels.AotContexts.NewtonRaphson ctx,
        uint gridDimX,
        uint blockDimX,
        uint sharedMemBytes)
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(
            ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32);
        workspace.RecordReciprocalMegaLaunchShape(blockDimX, gridDimX, sharedMemBytes);
        GpuBigIntDivRemKernels.LaunchReciprocalNewtonRaphsonMegaKernelPtr(
            ctx,
            gridDimX: gridDimX, blockDimX: blockDimX, sharedMemBytes: sharedMemBytes,
            hStream: workspace.Stream);
    }

    private sealed class OverrideState(int[] candidates)
    {
        public int[] Candidates { get; } = candidates;

        public ConcurrentDictionary<OverrideCacheKey, int> BlockSizes { get; } = new();
    }
}
