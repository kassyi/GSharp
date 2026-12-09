namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Runs the square-and-multiply ladder of a modular exponentiation from the host, on the workspace stream and without
/// a host synchronization between the steps (#2132): the result and the base stay in <c>n</c> words below the
/// normalized modulus <c>M = mod &lt;&lt; lz</c>, each step reduces its product by an n-word Barrett reduction
/// (<see cref="NWordBarrettLadder"/>), and one more reduction at the end brings the result back modulo <c>mod</c>.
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

    internal static NWordBarrettLadder PrepareLadder(GpuBigUInt baseVal, GpuBigUInt mod)
    {
        // A zero modulus throws DivideByZeroException here (one host read of its bit length).
        var constants = NWordBarrett.ComputeConstants(mod);
        try
        {
            return new NWordBarrettLadder(constants, baseVal);
        }
        catch
        {
            constants.Dispose();
            throw;
        }
    }

    // Walks the ladder and then reduces the result modulo mod, on every path: a caller that reads TempResult after
    // this call (the replay inside a user's capture included) reads the final value.
    internal static void ExecuteLadder(NWordBarrettLadder buffers, uint[] hostExp, int expWords)
    {
        WalkSteps(buffers, hostExp, expWords);
        buffers.ReduceFinal();
    }

    private static void WalkSteps(NWordBarrettLadder buffers, uint[] hostExp, int expWords)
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

    private static bool TryCaptureStepGraphs(
        NWordBarrettLadder buffers,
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

    private struct PlainStep(NWordBarrettLadder buffers, bool skipFirstStep) : ILadderStep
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
