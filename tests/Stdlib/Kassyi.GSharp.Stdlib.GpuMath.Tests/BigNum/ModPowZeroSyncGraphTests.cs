#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Tests for CUDA Graph capture and replay in <see cref="ModPowZeroSyncController"/>.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class ModPowZeroSyncGraphTests
{
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_LegacyCopyOnAnotherThreadDuringLadderCapture_BothSucceed()
    {
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(ModPow_LegacyCopyOnAnotherThreadDuringLadderCapture_BothSucceed);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ModPowZeroSyncGraphTests), Name);
            return;
        }

        const int Seed = 2391;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        using var operands = ZeroSyncOperands.Create(
            workspace, Seed, ZeroSyncOperands.FromWords([0x89ABCDEFu, 0x01234567u]), 2);

        // The ladder step takes no buffer from the pool while it is captured, so no lease can start the copy: the
        // captured body starts it after the multiply step, while the capture that ModPow's ladder uses is active.
        using (var buffers = ModPowZeroSyncController.PrepareLadder(operands.Base, operands.Mod))
        using (var legacyCopy = new LegacyCopyOnCapture(workspace))
        {
            CapturedStreamGraph? multiplyGraph = null;
            try
            {
                Assert.True(CapturedStreamGraph.TryCapture(workspace, () =>
                {
                    buffers.Multiply();
                    legacyCopy.Observer.CopyIfCapturing();
                }, out multiplyGraph));
                multiplyGraph.Launch();
            }
            finally
            {
                legacyCopy.Finish();
                multiplyGraph?.Dispose();
            }

            // Coverage witness: the legacy copy ran while the ladder capture was active.
            // A mutant of this test: without the `legacyCopy.Observer.CopyIfCapturing();` call above, the copy runs
            // after the capture and this check fails.
            Assert.True(legacyCopy.Observer.Fired, "The legacy copy never ran during an active graph capture.");

            // Neither the concurrent legacy-stream copy nor the captured step may fail.
            // mutant: CapturedStreamGraph.cs:NonBlockingStreamFlag `private const uint NonBlockingStreamFlag = 1;`
            // -> `private const uint NonBlockingStreamFlag = 0;` (the capture runs on a blocking stream, and the legacy
            // copy invalidates it: CudaErrorStreamCaptureInvalidated)
            // mutant: GpuWorkspace.cs:Stream `public IntPtr Stream => _manager?.Sessions.CurrentStream ?? _stream;`
            // -> `public IntPtr Stream => _stream;`
            Assert.Null(legacyCopy.Error);
            operands.Result.CopyFrom(buffers.TempResult, numWords: ZeroSyncOperands.NumWords);

            // The replayed multiply step leaves 1 · base mod M = base (the modulus has no leading zero bits and the
            // base is below it). It is compared with the base the test drew on the host, so no readback is on both
            // sides.
            // mutant: NWordBarrettLadder.cs:Multiply `_tempResult.CopyFrom(_remainder, numWords: NumWords)`
            // -> `NumWords - 1` (the top word of the result stays 0)
            Assert.True(operands.HostBase == operands.Result.ToBigInteger(), $"seed {Seed} step mismatch");
        }

        // The ladder of the public ModPow then captures and replays its graphs.
        // Bit length 32 + 25 = 57 and popcount 20 + 12 = 32: 32 multiplies + (57 - 1) squares = 88 steps (the square
        // after the top bit is not run), minus the eager first step = 87 graph launches.
        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);
        Assert.Equal(87L, workspace.ModPowGraphLaunches - launchesBefore);

        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {Seed} mismatch");
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_LegacyCopiesOnAnotherThreadInALoop_NoFailures()
    {
        CudaCapability.EnsureGpuAvailable();
        const string Name = nameof(ModPow_LegacyCopiesOnAnotherThreadInALoop_NoFailures);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(ModPowZeroSyncGraphTests), Name);
            return;
        }

        const int Seed = 2392;
        const int Iterations = 40;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        using var operands = ZeroSyncOperands.Create(
            workspace, Seed, ZeroSyncOperands.FromWords([0x89ABCDEFu, 0x01234567u]), 2);

        var copyLoop = new LegacyCopyLoop();
        var launchesBefore = workspace.ModPowGraphLaunches;
        try
        {
            for (var i = 0; i < Iterations; i++)
            {
                GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);
                var actual = operands.Result.ToBigInteger();
                Assert.True(operands.Expected == actual, $"seed {Seed} iteration {i} mismatch");
            }
        }
        finally
        {
            copyLoop.Stop();
        }

        // Non-blocking capture stream keeps concurrent legacy-stream copies free of implicit capture conflicts.
        // mutant: CapturedStreamGraph.cs:NonBlockingStreamFlag `private const uint NonBlockingStreamFlag = 1;`
        // -> `private const uint NonBlockingStreamFlag = 0;`
        Assert.Equal(0, copyLoop.Failures);
        Assert.Null(copyLoop.FirstError);
        Assert.True(copyLoop.Completed > 0, "Background thread completed zero legacy copies.");
        Assert.Equal(Iterations * 87L, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0x89ABCDEFu, 0x01234567u)] // odd low bit: eager first step is Multiply
    [InlineData(0x89ABCDEEu, 0x01234567u)] // even low bit: eager first step is Square
    public void ModPow_WhileAnotherThreadHoldsTheWorkspaceCapture_RunsThePlainLoop(uint expWord0, uint expWord1)
    {
        CudaCapability.EnsureGpuAvailable();
        var seed = 2393 + (int)(expWord0 & 1u);
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        using var operands = ZeroSyncOperands.Create(
            workspace, seed, ZeroSyncOperands.FromWords([expWord0, expWord1]), 2);

        var manager = (DefaultGpuMemoryManager)workspace.MemoryManager;
        using var deferralHeld = new ManualResetEventSlim(false);
        using var releaseDeferral = new ManualResetEventSlim(false);
        Exception? holderError = null;

        var holder = new Thread(() =>
        {
            CaptureDeferral? deferral = null;
            try
            {
                using var scope = workspace.ActivateContext();
                deferral = manager.Sessions.Begin();
                deferralHeld.Set();
                releaseDeferral.Wait();
            }
            catch (Exception ex)
            {
                holderError = ex;
                deferralHeld.Set();
            }
            finally
            {
                if (deferral is not null)
                {
                    using var scope = workspace.ActivateContext();
                    manager.ReturnDeferred(manager.Sessions.End(deferral).Buffers);
                }
            }
        });
        holder.Start();
        Assert.True(deferralHeld.Wait(TimeSpan.FromSeconds(10)), "Timed out waiting for holder thread deferral.");

        var launchesBefore = workspace.ModPowGraphLaunches;
        try
        {
            // When another thread holds the workspace capture session, ExecuteLadder must fall back to the plain
            // loop (skipping the eager first step) instead of throwing InvalidOperationException.
            // mutant: ModPowZeroSyncController.cs:WalkSteps
            // `if (!TryCaptureStepGraphs(buffers, out var multiplyGraph, out var squareGraph))`
            // -> throw InvalidOperationException instead of running the plain-loop fallback
            GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);
        }
        finally
        {
            releaseDeferral.Set();
            holder.Join();
        }

        Assert.Null(holderError);
        Assert.Equal(0L, workspace.ModPowGraphLaunches - launchesBefore);
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {seed} mismatch");
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(2048, 64)]
    [InlineData(2048, 2048)]
    [InlineData(4096, 64)]
    [InlineData(4096, 4096)]
    [InlineData(8192, 64)]
    public void ModPow_ZeroSyncGraphWidths_MatchesBigIntegerReference(int modulusBits, int expBits)
    {
        CudaCapability.EnsureGpuAvailable();

        var numWords = modulusBits / 32;
        var expWords = (expBits + 31) / 32;
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);

        var seed = 2346 + modulusBits * 17 + expBits;
        var random = new Random(seed);
        var modValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, modulusBits) | BigInteger.One;
        var baseValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, modulusBits) % modValue;
        var expValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, expBits);
        var expected = BigInteger.ModPow(baseValue, expValue, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, expWords);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
        using var gpuResult = new GpuBigUInt(workspace, numWords);

        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);
        var actual = gpuResult.ToBigInteger();

        // Result must match host BigInteger.ModPow and use CUDA Graph launches for wide moduli.
        // mutant: ModPowZeroSyncController.cs:OnSquare `squareGraph.Launch();`
        // -> `squareGraph.Launch(); squareGraph.Launch();`
        Assert.True(expected == actual, $"seed {seed}: expected {expected}, actual {actual}");
        Assert.True(workspace.ModPowGraphLaunches - launchesBefore > 0);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(64, true, 127)] // popcount 64 + (bit length 64 - 1)
    [InlineData(63, false, 64)] // popcount 1 + (bit length 64 - 1)
    public void ModPow_AllOnesAndPowerOfTwoExponents_MatchesReferenceAndLaunchCount(
        int bitCount,
        bool allOnes,
        int expectedSteps)
    {
        CudaCapability.EnsureGpuAvailable();

        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        var seed = 2347 + bitCount;
        var expValue = allOnes ? (BigInteger.One << bitCount) - 1 : BigInteger.One << bitCount;
        using var operands = ZeroSyncOperands.Create(workspace, seed, expValue, 2);

        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);

        // Every multiply and square step must execute; exact graph launches equal steps - 1 (after 1 eager step).
        // mutant: ModPowZeroSyncController.cs:OnMultiply `multiplyGraph.Launch();` -> removed
        // mutant: ModPowZeroSyncController.cs:OnSquare `workspace.CountModPowGraphLaunch();` -> removed
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {seed} mismatch");
        Assert.Equal(expectedSteps - 1L, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_SparseExponentWithZeroWordsInPaddedBuffer_StopsAtTheTopSetBit()
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = ZeroSyncOperands.NumWords;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        const int Seed = 2349;
        using var operands = ZeroSyncOperands.Create(workspace, Seed, (BigInteger.One << 200) + 1, NumWords);

        // Bit length 201 and popcount 2: 2 multiplies + 200 squares = 202 steps, minus 1 eager first step = 201 graph
        // launches.
        const long ExpectedLaunches = 201L;
        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);

        // The walk must stop at the top set bit (bit 200) rather than run the zero words of the padded buffer.
        // mutant: ModPowZeroSyncController.cs:BitLength `return BitLengthOfTopWord(i, hostExp[i]);`
        // -> `return (long)expWords * 32;` (the walk would square through the zero words)
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {Seed} mismatch");
        Assert.Equal(ExpectedLaunches, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0u, 0L)]
    [InlineData(1u, 0L)]
    [InlineData(2u, 0L)] // 1 multiply + 1 square = 2 steps
    [InlineData(3u, 2L)] // 2 multiplies + 1 square = 3 steps, first step multiply
    [InlineData(4u, 2L)] // 1 multiply + 2 squares = 3 steps, first step square
    [InlineData(5u, 3L)] // 2 multiplies + 2 squares = 4 steps
    [InlineData(8u, 3L)] // 1 multiply + 3 squares = 4 steps
    [InlineData(7u, 4L)] // 3 multiplies + 2 squares = 5 steps
    [InlineData(9u, 4L)] // 2 multiplies + 3 squares = 5 steps
    public void ModPow_FewStepsAndMinimumGraphStepsBoundary_UsesExpectedPathAndMatchesReference(
        uint expWord,
        long expectedLaunches)
    {
        CudaCapability.EnsureGpuAvailable();

        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        var seed = 2350 + (int)expWord;
        using var operands = ZeroSyncOperands.Create(workspace, seed, new BigInteger(expWord), 1);

        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);

        // Below MinimumGraphSteps (3) the plain loop must run with 0 graph launches; from 3 steps (popcount + bit
        // length - 1) on, graph playback runs all steps but the eager first one.
        // mutant: ModPowZeroSyncController.cs:MinimumGraphSteps `MinimumGraphSteps = 3;` -> `MinimumGraphSteps = 0;`
        // mutant: ModPowZeroSyncController.cs:MinimumGraphSteps `MinimumGraphSteps = 3;` -> `MinimumGraphSteps = 2;`
        // mutant: ModPowZeroSyncController.cs:MinimumGraphSteps `MinimumGraphSteps = 3;` -> `MinimumGraphSteps = 4;`
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {seed}, exp {expWord} mismatch");
        Assert.Equal(expectedLaunches, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    // The exponent is low + 2^topBit (topBit -1 adds nothing). It sits in the fewest words that hold it, or in a buffer
    // as wide as the modulus. Graph launches must be steps - 1 from MinimumGraphSteps on and 0 below it.
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2048, 0UL, -1, false)]
    [InlineData(2048, 1UL, -1, false)]
    [InlineData(2048, 2UL, -1, false)] // 2 steps: plain loop
    [InlineData(2048, 3UL, -1, false)] // 3 steps: graph
    [InlineData(2048, 3UL, -1, true)]
    [InlineData(2048, 5UL, -1, false)]
    [InlineData(2048, 7UL, -1, false)]
    [InlineData(2048, 65537UL, -1, false)]
    [InlineData(2048, 65537UL, -1, true)]
    [InlineData(2048, 0x7FFFFFFFUL, -1, false)] // 2^31 - 1
    [InlineData(2048, ulong.MaxValue, -1, false)] // 2^64 - 1
    [InlineData(2048, 12345UL, 63, false)] // top bit is bit 31 of word 1, odd: first step multiply
    [InlineData(2048, 12346UL, 63, false)] // same, even: first step square
    [InlineData(2048, 12345UL, 64, false)] // top bit is bit 0 of word 2
    [InlineData(2048, 12345UL, 64, true)]
    [InlineData(8192, 0UL, -1, false)]
    [InlineData(8192, 1UL, -1, false)]
    [InlineData(8192, 2UL, -1, false)]
    [InlineData(8192, 3UL, -1, false)]
    [InlineData(8192, 7UL, -1, false)]
    [InlineData(8192, 65537UL, -1, false)]
    [InlineData(8192, 65537UL, -1, true)]
    [InlineData(8192, ulong.MaxValue, -1, false)]
    [InlineData(8192, 12345UL, 63, false)]
    [InlineData(8192, 12346UL, 63, false)]
    [InlineData(8192, 12345UL, 64, true)]
    public void ModPow_ExponentShapesAndBufferWidths_MatchesReferenceAndStepCount(
        int modulusBits,
        ulong low,
        int topBit,
        bool fullWidthBuffer)
    {
        CudaCapability.EnsureGpuAvailable();

        var numWords = modulusBits / 32;
        var exponent = new BigInteger(low) + (topBit >= 0 ? BigInteger.One << topBit : BigInteger.Zero);
        var expWords = fullWidthBuffer ? numWords : Math.Max(1, (int)((exponent.GetBitLength() + 31) / 32));
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);

        var seed = 2132 + modulusBits + (int)(low & 0xFFFF) + topBit;
        var random = new Random(seed);
        var modValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, modulusBits) | BigInteger.One;
        var baseValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, modulusBits) % modValue;
        var expected = BigInteger.ModPow(baseValue, exponent, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(workspace, exponent, expWords);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
        using var gpuResult = new GpuBigUInt(workspace, numWords);

        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

        // popcount + bit length - 1 steps (0 for exponent 0); the graph path launches all but the eager first one.
        // mutant: ModPowZeroSyncController.cs:WalkLadder `j < top - 1` -> `j < top` (one launch too many)
        // mutant: ModPowZeroSyncController.cs:WalkLadder `j < top - 1` -> `j < top - 2` (a square is missing: value)
        // mutant: ModPowZeroSyncController.cs:WalkSteps `if (counter.FirstIsMultiply)`
        // -> `if (!counter.FirstIsMultiply)`
        var steps = exponent.IsZero ? 0 : (int)(PopCount(exponent) + exponent.GetBitLength() - 1);
        var expectedLaunches = steps < ModPowZeroSyncController.MinimumGraphSteps ? 0L : steps - 1L;
        Assert.True(expected == gpuResult.ToBigInteger(), $"seed {seed}, exponent {exponent} mismatch");
        Assert.Equal(expectedLaunches, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    private static long PopCount(BigInteger value)
    {
        long count = 0;
        foreach (var b in value.ToByteArray(isUnsigned: true))
        {
            count += BitOperations.PopCount(b);
        }

        return count;
    }

    // With leading zero bits in the modulus the final reduction does work, and it is captured with the steps.
    // mutant: ModPowZeroSyncController.cs:ExecuteLadder `buffers.ReduceFinal();` -> removed (the 31 row only)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0)]
    [InlineData(31)]
    public void ExecuteLadder_InsideUserStreamCapture_SkipsInternalCaptureAndReplaysCorrectly(int leadingZeroBits)
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = ZeroSyncOperands.NumWords;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        const int Seed = 2351;
        using var operands =
            ZeroSyncOperands.Create(workspace, Seed, (BigInteger.One << 64) - 1, 2, leadingZeroBits);
        Assert.Equal(NumWords * 32 - leadingZeroBits, (int)operands.Mod.ToBigInteger().GetBitLength());

        // Run one ModPow call before stream capture so pooled buffers and loaded modules are already initialized.
        GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {Seed} pre-capture call mismatch");

        using var buffers = ModPowZeroSyncController.PrepareLadder(operands.Base, operands.Mod);
        uint[] hostExp = [uint.MaxValue, uint.MaxValue];

        var launchesBefore = workspace.ModPowGraphLaunches;
        var graph = IntPtr.Zero;
        var graphExec = IntPtr.Zero;
        // No workspace deferral is taken here: the ladder must refuse the internal capture by seeing the user capture,
        // not because a deferral of the test makes the internal capture fail and the ladder fall back.
        try
        {
            workspace.Provider.BeginCapture(workspace.Stream);
            // CaptureChecks.IsCapturing(workspace) must skip nested graph capture inside a user-started capture.
            // mutant: ModPowZeroSyncController.cs:WalkSteps `CaptureChecks.IsCapturing(buffers.Workspace))`
            //   -> `false)`
            ModPowZeroSyncController.ExecuteLadder(buffers, hostExp, 2);
            graph = workspace.Provider.EndCapture(workspace.Stream);
            graphExec = workspace.Provider.InstantiateGraph(graph);
            workspace.Provider.LaunchGraph(graphExec, workspace.Stream);
            workspace.Provider.SynchronizeStream(workspace.Stream);

            operands.Result.CopyFrom(buffers.TempResult, numWords: NumWords);
            Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {Seed} captured replay mismatch");
            Assert.Equal(0L, workspace.ModPowGraphLaunches - launchesBefore);
            workspace.ThrowIfDeviceErrors();
        }
        finally
        {
            if (graph == IntPtr.Zero)
            {
                AbortUserStreamCaptureIfActive(workspace);
            }

            if (graph != IntPtr.Zero || graphExec != IntPtr.Zero)
            {
                workspace.Provider.DestroyGraph(graph, graphExec);
            }
        }
    }

    private static void AbortUserStreamCaptureIfActive(GpuWorkspace workspace)
    {
        using var scope = workspace.ActivateContext();
        if (CudaDriverApi.cuStreamIsCapturing(workspace.Stream, out var status) == CUresult.CudaSuccess &&
            status != CUstreamCaptureStatus.None)
        {
            CudaDriverApi.cuStreamEndCapture(workspace.Stream, out var aborted);
            if (aborted != IntPtr.Zero)
            {
                CudaDriverApi.cuGraphDestroy(aborted);
            }
        }
    }
}
