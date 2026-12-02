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

        var manager = (DefaultGpuMemoryManager)workspace.MemoryManager;
        using var legacyCopy = new LegacyCopyOnCapture(workspace);
        var launchesBefore = workspace.ModPowGraphLaunches;
        manager.Observer = legacyCopy.Observer;
        try
        {
            GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);
        }
        finally
        {
            manager.Observer = null;
            legacyCopy.Finish();
        }

        // Coverage witness: the legacy copy ran while the ladder capture was active, and graph playback ran.
        // Word 0 (0x89ABCDEF): 32 squares + 20 multiplies = 52; word 1 (0x01234567): 25 squares + 12 multiplies = 37;
        // total 89 steps, minus the eager first step = 88 graph launches.
        Assert.True(legacyCopy.Observer.Fired, "The memory observer never observed an active graph capture.");
        Assert.Equal(88L, workspace.ModPowGraphLaunches - launchesBefore);

        // Neither the concurrent legacy-stream copy nor ModPow may fail, and the result must match BigInteger.ModPow.
        // mutant: CapturedStreamGraph.cs:TryBeginRecording `graphProvider.BeginCapture(captureStream);`
        // -> `graphProvider.BeginCapture(workspace.BaseStream);`
        // mutant: CapturedStreamGraph.cs:NonBlockingStreamFlag `private const uint NonBlockingStreamFlag = 1;`
        // -> `private const uint NonBlockingStreamFlag = 0;`
        // mutant: GpuWorkspace.cs:Stream `public IntPtr Stream => _manager?.Sessions.CurrentStream ?? _stream;`
        // -> `public IntPtr Stream => _stream;`
        Assert.Null(legacyCopy.Error);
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
        Assert.Equal(Iterations * 88L, workspace.ModPowGraphLaunches - launchesBefore);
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
            // mutant: ModPowZeroSyncController.cs:ExecuteLadder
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
    [InlineData(64, true, 128)]
    [InlineData(63, false, 65)]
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
    public void ModPow_SparseExponentWithZeroWordsInPaddedBuffer_BreaksAtTopNonZeroWord()
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = ZeroSyncOperands.NumWords;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        const int Seed = 2349;
        using var operands = ZeroSyncOperands.Create(workspace, Seed, (BigInteger.One << 200) + 1, NumWords);

        // Word 0 has 1 mul + 32 sq = 33; words 1..5 have 5 * 32 = 160 sq; word 6 has 32 sq + 1 mul = 33;
        // total = 226 steps, minus 1 eager first step = 225 graph launches.
        const long ExpectedLaunches = 225L;
        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(operands.Base, operands.Exp, operands.Mod, operands.Result);

        // Outer all-zero break must stop at word 7 rather than launching 56 full words of 32 squarings plus 1
        // squaring of the last word (1793 extra launches).
        // mutant: ModPowZeroSyncController.cs:WalkLadder `IsRemainingAllZero(hostExp, i, expWords)) { break;` -> removed
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {Seed} mismatch");
        Assert.Equal(ExpectedLaunches, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0u, 0L)]
    [InlineData(1u, 0L)]
    [InlineData(2u, 0L)]
    [InlineData(3u, 0L)]
    [InlineData(4u, 0L)]
    [InlineData(5u, 4L)]
    [InlineData(8u, 4L)]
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

        // Below MinimumGraphSteps (5) the plain loop must run with 0 graph launches; at 5 steps, graph playback runs.
        // mutant: ModPowZeroSyncController.cs:MinimumGraphSteps `internal const int MinimumGraphSteps = 5;` -> `... = 0;`
        Assert.True(operands.Expected == operands.Result.ToBigInteger(), $"seed {seed}, exp {expWord} mismatch");
        Assert.Equal(expectedLaunches, workspace.ModPowGraphLaunches - launchesBefore);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ExecuteLadder_InsideUserStreamCapture_SkipsInternalCaptureAndReplaysCorrectly()
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = ZeroSyncOperands.NumWords;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);

        const int Seed = 2351;
        using var operands = ZeroSyncOperands.Create(workspace, Seed, (BigInteger.One << 64) - 1, 2);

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
            // mutant: ModPowZeroSyncController.cs:ExecuteLadder `CaptureChecks.IsCapturing(buffers.Workspace) ||` -> removed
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
