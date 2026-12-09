namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Encapsulates the host-orchestrated square-and-multiply algorithm loop for modular exponentiation.
/// Uses zero-sync Barrett reduction to execute entirely asynchronously without host-device synchronization.
/// </summary>
internal static class ModPowZeroSyncController
{
    // Interleaved sweep comparing CUDA Graph replay against the plain ladder loop across 1056 (33 words), 2048, and
    // 8192 bits (#2346). The ratios below compare the ladder alone (graph replay vs plain loop; the setup before the
    // ladder differs between runs by more than the gain, so the whole-ModPow ratio is noisier). At 1056 bits, 4 steps
    // lose (0.98x and 0.99x) and 5 steps win (1.09x and 1.14x, the two 5-step cases); at 5 steps the graph also wins at
    // 2048 bits (1.34x and 1.24x) and at 8192 bits (1.39x and 1.34x). 5 is the smallest step count that does not lose
    // at any measured width.
    internal const int MinimumGraphSteps = 5;

    public static void Execute(GpuBigUInt baseVal, GpuBigUInt exp, GpuBigUInt mod, GpuBigUInt resultBuffer)
    {
        var expWords = exp.NumWords;
        using var buffers = PrepareLadder(baseVal, mod);
        var hostExp = ArrayPool<uint>.Shared.Rent(expWords);
        try
        {
            exp.Workspace.Provider.CopyDeviceToHost(hostExp, exp.DevicePointer, expWords, exp.Workspace.Stream);
            ExecuteLadder(buffers, hostExp, expWords);
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(hostExp);
        }

        resultBuffer.CopyFrom(buffers.TempResult, numWords: buffers.NumWords);
    }

    internal static LadderBuffers PrepareLadder(GpuBigUInt baseVal, GpuBigUInt mod)
    {
        var workspace = baseVal.Workspace;
        var n = baseVal.NumWords;
        var modActualBits = GpuBigIntDivRem.GetActualBits(mod);
        if (modActualBits == 0)
        {
            throw new DivideByZeroException();
        }

        const int MarginBits = 512;
        var aActualWords = 4 * n;
        var targetBits = n * 32 + aActualWords * 32 + MarginBits;

        GpuBigUInt tempResult = default;
        GpuBigUInt tempBase = default;
        GpuBigUInt reciprocalOfMod = default;
        try
        {
            tempResult = new GpuBigUInt(workspace, 2 * n);
            // tempResult = 1 mod mod on the device (0 for modulus 1) so exponent 0 returns a reduced value.
            GpuBigIntDivRemKernels.LaunchInitializeOneModuloKernelPtr(
                tempResult.ToProxy(), mod.ToProxy(), n,
                gridDimX: 1, blockDimX: 1, hStream: workspace.Stream);

            reciprocalOfMod = ComputeModulusReciprocal(workspace, mod, n, modActualBits, targetBits, MarginBits / 32);
            tempBase = ReduceInitialBase(workspace, baseVal, mod, reciprocalOfMod, targetBits, aActualWords, n);
            return new LadderBuffers(tempResult, tempBase, mod, reciprocalOfMod, targetBits, aActualWords, n);
        }
        catch
        {
            tempBase.Dispose();
            reciprocalOfMod.Dispose();
            tempResult.Dispose();
            throw;
        }
    }

    internal static void ExecuteLadder(LadderBuffers buffers, uint[] hostExp, int expWords)
    {
        var counter = CountLadder(hostExp, expWords);
        if (counter.Steps < MinimumGraphSteps ||
            CaptureChecks.IsCapturing(buffers.Workspace) ||
            GpuKernelLoader.IsCpuFallbackMode)
        {
            var plain = new PlainStep(buffers, skipFirstStep: false);
            WalkLadder(hostExp, expWords, ref plain);
            return;
        }

        // Run the first step eagerly; the replay (or fallback) loop skips it. The walk says which step comes first.
        if (counter.FirstIsMultiply)
        {
            buffers.Multiply();
        }
        else
        {
            buffers.Square();
        }

        if (!TryCaptureStepGraphs(buffers, out var multiplyGraph, out var squareGraph))
        {
            // Another thread holds this workspace's capture session; finish the ladder without graphs.
            var fallback = new PlainStep(buffers, skipFirstStep: true);
            WalkLadder(hostExp, expWords, ref fallback);
            return;
        }

        using (multiplyGraph)
        using (squareGraph)
        {
            var replay = new GraphReplayStep(buffers.Workspace, multiplyGraph, squareGraph);
            WalkLadder(hostExp, expWords, ref replay);
        }
    }

    // The step count is a long: the exponent can hold up to int.MaxValue * 32 bits, more than an int counts.
    internal static long CountLadderSteps(uint[] hostExp, int expWords) => CountLadder(hostExp, expWords).Steps;

    private static CountStep CountLadder(uint[] hostExp, int expWords)
    {
        CountStep counter = default;
        WalkLadder(hostExp, expWords, ref counter);
        return counter;
    }

    private static GpuBigUInt ComputeModulusReciprocal(
        GpuWorkspace workspace, GpuBigUInt mod, int n, int modActualBits, int targetBits, int marginWords)
    {
        var lz = n * 32 - modActualBits;
        using var bNorm = new GpuBigUInt(workspace, n);
        // lz is the count of leading zero bits of the modulus in its n words: only zero bits are shifted out.
        GpuBigIntMath.ShiftLeftUnchecked(mod, lz, bNorm);

        var targetWords = (targetBits + 31) / 32 + 1;
        using var reciprocalNorm = new GpuBigUInt(workspace, targetWords);
        GpuBigIntDivRem.Reciprocal(bNorm, reciprocalNorm, targetBits, marginWords);

        var reciprocalOfMod = new GpuBigUInt(workspace, targetWords);
        try
        {
            // The reciprocal shifted by lz is at most 2^targetBits (as in DivRem), which the targetWords words (one
            // word to spare) hold.
            GpuBigIntMath.ShiftLeftUnchecked(reciprocalNorm, lz, reciprocalOfMod);
            return reciprocalOfMod;
        }
        catch
        {
            reciprocalOfMod.Dispose();
            throw;
        }
    }

    private static GpuBigUInt ReduceInitialBase(
        GpuWorkspace workspace, GpuBigUInt baseVal, GpuBigUInt mod, GpuBigUInt reciprocalOfMod,
        int targetBits, int aActualWords, int n)
    {
        var tempBase = new GpuBigUInt(workspace, 2 * n);
        try
        {
            tempBase.CopyFrom(baseVal, numWords: n);
            using var tempBaseQ = new GpuBigUInt(workspace, 4 * n);
            using var tempBaseR = new GpuBigUInt(workspace, 4 * n);
            using var extendedTempBase = new GpuBigUInt(workspace, 4 * n);
            extendedTempBase.CopyFrom(tempBase, numWords: 2 * n);
            GpuBigIntDivRem.ReduceZeroSync(
                extendedTempBase, mod, reciprocalOfMod, targetBits, aActualWords, tempBaseQ, tempBaseR);
            tempBase.CopyFrom(tempBaseR, numWords: 2 * n);
            return tempBase;
        }
        catch
        {
            tempBase.Dispose();
            throw;
        }
    }

    private static bool TryCaptureStepGraphs(
        LadderBuffers buffers,
        [NotNullWhen(true)] out CapturedStreamGraph? multiplyGraph,
        [NotNullWhen(true)] out CapturedStreamGraph? squareGraph)
    {
        if (!CapturedStreamGraph.TryCapture(buffers.Workspace, buffers.Multiply, out multiplyGraph))
        {
            squareGraph = null;
            return false;
        }

        try
        {
            if (CapturedStreamGraph.TryCapture(buffers.Workspace, buffers.Square, out squareGraph))
            {
                return true;
            }
        }
        catch
        {
            multiplyGraph.Dispose();
            throw;
        }

        multiplyGraph.Dispose();
        multiplyGraph = null;
        squareGraph = null;
        return false;
    }

    // Walks bits 0 .. top - 1 of the exponent (top is its bit length): multiply when the bit is set, square after every
    // bit except the last, because the square after the top bit would only change the base nobody reads again. The
    // steps are popcount(e) + bitlen(e) - 1, and 0 for e = 0, however wide the buffer around the exponent is.
    private static void WalkLadder<TStep>(uint[] hostExp, int expWords, ref TStep step)
        where TStep : struct, ILadderStep
    {
        var top = BitLength(hostExp, expWords);
        for (long j = 0; j < top; j++)
        {
            if (((hostExp[j >> 5] >> (int)(j & 31)) & 1u) != 0)
            {
                step.OnMultiply();
            }

            if (j < top - 1)
            {
                step.OnSquare();
            }
        }
    }

    private static long BitLength(uint[] hostExp, int expWords)
    {
        for (var i = expWords - 1; i >= 0; i--)
        {
            if (hostExp[i] != 0)
            {
                return BitLengthOfTopWord(i, hostExp[i]);
            }
        }

        return 0;
    }

    // The bit length of an exponent whose highest non-zero word is word at wordIndex. A long, because wordIndex * 32
    // passes int.MaxValue from wordIndex 2^26 on (a 256 MB exponent), where an int would wrap and the walk would run
    // no step at all.
    internal static long BitLengthOfTopWord(int wordIndex, uint word) =>
        (long)wordIndex * 32 + 32 - BitOperations.LeadingZeroCount(word);

    internal sealed class LadderBuffers : IDisposable
    {
        private readonly GpuBigUInt _tempResult;
        private readonly GpuBigUInt _tempBase;
        private readonly GpuBigUInt _mod;
        private readonly GpuBigUInt _reciprocalOfMod;
        private readonly GpuBigUInt _tempMul;
        private readonly GpuBigUInt _tempQ;
        private readonly GpuBigUInt _tempR;
        private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch? _productScratch;
        private readonly int _targetBits;
        private readonly int _aActualWords;

        // Takes the buffers of the arguments marked as owned, and allocates the three buffers of a step (4 * numWords
        // words each) and the NTT scratch of its products itself; when that fails, it releases the ones it made and
        // the caller still owns the arguments.
        public LadderBuffers(
            [TakesOwnership] GpuBigUInt tempResult,
            [TakesOwnership] GpuBigUInt tempBase,
            GpuBigUInt mod,
            [TakesOwnership] GpuBigUInt reciprocalOfMod,
            int targetBits,
            int aActualWords,
            int numWords)
        {
            NumWords = numWords;
            _mod = mod;
            _targetBits = targetBits;
            _aActualWords = aActualWords;
            GpuBigUInt tempMul = default;
            GpuBigUInt tempQ = default;
            GpuBigUInt tempR = default;
            Ntt35ConvolutionLauncher.NttMultiplyScratch? productScratch = null;
            try
            {
                var workspace = tempResult.Workspace;
                tempMul = new GpuBigUInt(workspace, 4 * numWords);
                tempQ = new GpuBigUInt(workspace, 4 * numWords);
                tempR = new GpuBigUInt(workspace, 4 * numWords);
                if (!GpuKernelLoader.IsCpuFallbackMode)
                {
                    // Both products of a step have 2 * numWords-word factors and a 4 * numWords-word product, and
                    // the steps run one after another on the workspace stream, so the square and the multiply share
                    // one scratch (as QuadraticDeviceModulus does).
                    productScratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 4 * numWords);
                }
            }
            catch
            {
                // Not reached while the scratch is the last allocation of the try (a failed Allocate releases its
                // own buffers and leaves this null); kept, written out (not '?.'), so that the ownership analyzer
                // (GSH0022) sees the release.
                if (productScratch != null)
                {
                    productScratch.Dispose();
                }

                tempR.Dispose();
                tempQ.Dispose();
                tempMul.Dispose();
                throw;
            }

            _tempResult = tempResult;
            _tempBase = tempBase;
            _reciprocalOfMod = reciprocalOfMod;
            _tempMul = tempMul;
            _tempQ = tempQ;
            _tempR = tempR;
            _productScratch = productScratch;
        }

        public GpuWorkspace Workspace => _tempResult.Workspace;

        public GpuBigUInt TempResult => _tempResult;

        public int NumWords { get; }

        /// <summary>Gets the NTT scratch of both products, or <see langword="null"/> in CPU fallback mode.</summary>
        internal Ntt35ConvolutionLauncher.NttMultiplyScratch? ProductScratch => _productScratch;

        public void Multiply()
        {
            MultiplyProduct();
            GpuBigIntDivRem.ReduceZeroSync(
                _tempMul, _mod, _reciprocalOfMod, _targetBits, _aActualWords, _tempQ, _tempR);
            _tempResult.CopyFrom(_tempR, numWords: 2 * NumWords);
        }

        public void Square()
        {
            SquareProduct();
            GpuBigIntDivRem.ReduceZeroSync(
                _tempMul, _mod, _reciprocalOfMod, _targetBits, _aActualWords, _tempQ, _tempR);
            _tempBase.CopyFrom(_tempR, numWords: 2 * NumWords);
        }

        /// <summary>
        /// Writes <c>result * base</c> (2 * numWords words each) into the 4 * numWords-word product buffer.
        /// </summary>
        internal void MultiplyProduct()
        {
            // The route of GpuBigIntMath.Mul for these operands: GpuBigIntMath.MulCore (GpuBigIntMath.cs) passes the
            // product-wide buffer through unchanged, GSharpKernelProvider.AdvancedMathProvider picks
            // KernelAdvancedMathHandler unless GpuKernelLoader.IsCpuFallbackMode, and KernelAdvancedMathHandler.Mul
            // (the line `var isSquaring = ...`) multiplies two different operands by Ntt35ConvolutionLauncher.Multiply
            // at every width, with a scratch it rents from the pool. The same call runs here with the scratch this
            // instance owns, so a captured step has no lease and no return of it. The CPU fallback has no scratch and
            // keeps GpuBigIntMath.Mul.
            if (_productScratch is { } scratch)
            {
                Ntt35ConvolutionLauncher.Multiply(Workspace, _tempResult, _tempBase, _tempMul, scratch);
                return;
            }

            GpuBigIntMath.Mul(_tempResult, _tempBase, _tempMul);
        }

        /// <summary>Writes <c>base * base</c> (2 * numWords words) into the 4 * numWords-word product buffer.</summary>
        internal void SquareProduct()
        {
            // As MultiplyProduct: KernelAdvancedMathHandler.Mul takes `isSquaring` for one operand pointer and word
            // count, and then calls Ntt35ConvolutionLauncher.Square.
            if (_productScratch is { } scratch)
            {
                Ntt35ConvolutionLauncher.Square(Workspace, _tempBase, _tempMul, scratch);
                return;
            }

            GpuBigIntMath.Mul(_tempBase, _tempBase, _tempMul);
        }

        public void Dispose()
        {
            // Written out (not '?.') so that the ownership analyzer (GSH0022) sees the call.
            if (_productScratch != null)
            {
                _productScratch.Dispose();
            }

            _tempR.Dispose();
            _tempQ.Dispose();
            _tempMul.Dispose();
            _tempBase.Dispose();
            _reciprocalOfMod.Dispose();
            _tempResult.Dispose();
        }
    }

    /// <summary>Receives each multiply and square step visited by <see cref="WalkLadder{TStep}"/>.</summary>
    private interface ILadderStep
    {
        /// <summary>Handles a multiply step for a set exponent bit.</summary>
        void OnMultiply();

        /// <summary>Handles a squaring step for the current exponent bit.</summary>
        void OnSquare();
    }

    private struct CountStep : ILadderStep
    {
        public long Steps;

        /// <summary>
        /// Gets whether the first step of the walk is a multiply (false when it is a square or there is none).
        /// </summary>
        public bool FirstIsMultiply;

        public void OnMultiply()
        {
            if (Steps == 0)
            {
                FirstIsMultiply = true;
            }

            Steps++;
        }

        public void OnSquare() => Steps++;
    }

    private struct PlainStep(LadderBuffers buffers, bool skipFirstStep) : ILadderStep
    {
        private bool _skipFirstStep = skipFirstStep;

        public void OnMultiply()
        {
            if (ConsumeSkip())
            {
                return;
            }

            buffers.Multiply();
        }

        public void OnSquare()
        {
            if (ConsumeSkip())
            {
                return;
            }

            buffers.Square();
        }

        private bool ConsumeSkip()
        {
            if (!_skipFirstStep)
            {
                return false;
            }

            _skipFirstStep = false;
            return true;
        }
    }

    private struct GraphReplayStep(
        GpuWorkspace workspace,
        CapturedStreamGraph multiplyGraph,
        CapturedStreamGraph squareGraph) : ILadderStep
    {
        private bool _skipFirstStep = true;

        public void OnMultiply()
        {
            if (ConsumeSkip())
            {
                return;
            }

            multiplyGraph.Launch();
            workspace.CountModPowGraphLaunch();
        }

        public void OnSquare()
        {
            if (ConsumeSkip())
            {
                return;
            }

            squareGraph.Launch();
            workspace.CountModPowGraphLaunch();
        }

        private bool ConsumeSkip()
        {
            if (!_skipFirstStep)
            {
                return false;
            }

            _skipFirstStep = false;
            return true;
        }
    }
}
