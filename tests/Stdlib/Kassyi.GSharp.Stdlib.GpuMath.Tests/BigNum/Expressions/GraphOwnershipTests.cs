#nullable enable
using Kassyi.GSharp.Core;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Expressions;

/// <summary>
/// Ownership of the buffers a CUDA graph uses: the graph owns its result and the buffers freed
/// while it was captured, owns the expression it was compiled from, and refuses to run after an operand it reads was
/// freed.
/// </summary>
/// <remarks>
/// Each test uses its own workspace and compares the allocation counters with a snapshot taken before the graph is
/// compiled. All values have <see cref="Words"/> words, so freed buffers of that size are the ones the next allocations
/// receive.
/// </remarks>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class GraphOwnershipTests : IDisposable
{
    private const int Words = 8;

    private static readonly BigInteger s_a = BigInteger.Parse("123456789012345678901234567890");
    private static readonly BigInteger s_b = BigInteger.Parse("987654321098765432109876543210");
    private static readonly BigInteger s_c = BigInteger.Parse("555555555555555555555555555555");
    private static readonly BigInteger s_d = BigInteger.Parse("111111111111111111111111111111");

    private readonly GpuTestWorkspace _testWorkspace;
    private readonly GpuBigInt _a;
    private readonly GpuBigInt _b;
    private readonly GpuBigInt _c;
    private readonly GpuBigInt _d;

    public GraphOwnershipTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(64, GpuExecutionEngine.GSharpAot);
        GpuBigInt a = default;
        GpuBigInt b = default;
        GpuBigInt c = default;
        GpuBigInt d = default;
        try
        {
            a = Create(_testWorkspace.Workspace, s_a);
            b = Create(_testWorkspace.Workspace, s_b);
            c = Create(_testWorkspace.Workspace, s_c);
            d = Create(_testWorkspace.Workspace, s_d);
            _a = a;
            _b = b;
            _c = c;
            _d = d;
        }
        catch
        {
            d.Dispose();
            c.Dispose();
            b.Dispose();
            a.Dispose();
            _testWorkspace.Dispose();
            throw;
        }
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose()
    {
        _a.Dispose();
        _b.Dispose();
        _c.Dispose();
        _d.Dispose();
        _testWorkspace.Dispose();
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CompiledGraph_OwnsItsResult()
    {
        // The graph owns its result (G1): Result is a view, it lives until the graph is disposed, and disposing the
        // graph returns every buffer the compilation leased.
        // mutant: GraphHandles.Destroy without freeing the result (LiveBuffers stays one higher)
        var start = Workspace.GetMemoryStatistics();
        var graph = ((GpuBigIntExpr)_a + _b).CompileToGraph(Workspace);
        graph.Execute();
        var value = Read(graph.Result);
        graph.Dispose();

        Assert.Equal(s_a + s_b, value);
        Assert.Equal(start.LiveBuffers, Workspace.GetMemoryStatistics().LiveBuffers);
        Assert.True(ResultThrowsAfterDispose(graph));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void EvaluateWithCudaGraph_ResultBelongsToTheCaller()
    {
        // EvaluateWithCudaGraph detaches the result from its internal graph: the caller owns it and returns it with
        // Dispose, so ten evaluations leave the live count where it was, and the expression stays usable.
        // mutant: EvaluateWithCudaGraph without DetachResult (the graph frees the value it returns)
        var expression = (GpuBigIntExpr)_a + _b;
        using (expression.EvaluateWithCudaGraph(Workspace))
        {
        }

        var start = Workspace.GetMemoryStatistics();
        for (var i = 0; i < 10; i++)
        {
            using var result = expression.EvaluateWithCudaGraph(Workspace);
            Assert.Equal(s_a + s_b, Read(result));
        }

        Assert.Equal(start.LiveBuffers, Workspace.GetMemoryStatistics().LiveBuffers);
        using var direct = expression.Evaluate(Workspace);
        Assert.Equal(s_a + s_b, Read(direct));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_KeepsFreedIntermediatesOutOfThePool()
    {
        // An intermediate result freed while the graph is captured stays with the graph (G3): an allocation made after
        // the compilation never receives it, so replaying the graph cannot overwrite the new owner's value.
        // mutant: DefaultGpuMemoryManager.Free without the capture branch (the intermediate goes to the shared pool)
        var start = Workspace.GetMemoryStatistics();
        using var graph = (((GpuBigIntExpr)_a + _b) + _c).CompileToGraph(Workspace);
        var deferred = Workspace.GetMemoryStatistics().DeferredBuffers - start.DeferredBuffers;

        var pattern = Enumerable.Range(1, Words).Select(static i => 0x9E3779B9u * (uint)i).ToArray();
        using var other = new GpuBigUInt(Workspace, pattern);
        graph.Execute();
        graph.Execute();

        Assert.True(deferred >= 1, $"deferred {deferred}");
        Assert.Equal(pattern, other.ToHostArray());
        Assert.Equal(s_a + s_b + s_c, Read(graph.Result));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Capture_IntermediateReusedAsResult_IsReturnedOnce()
    {
        // In ((a + b) + c) + d the buffer of a + b is freed during the capture and taken again for the final result
        // (G3b). It must leave the deferred set when it is taken, or disposing the graph returns it twice and two later
        // allocations share it.
        // mutant: DefaultGpuMemoryManager.Allocate does not remove a reused buffer from the deferred set
        var start = Workspace.GetMemoryStatistics();
        var graph = ((((GpuBigIntExpr)_a + _b) + _c) + _d).CompileToGraph(Workspace);
        graph.Execute();
        var value = Read(graph.Result);
        graph.Dispose();

        var pointers = new HashSet<IntPtr>();
        var allocated = new List<GpuBigUInt>();
        try
        {
            for (var i = 0; i < 4; i++)
            {
                var next = new GpuBigUInt(Workspace, Words);
                AddOwned(allocated, next);
                pointers.Add(next.DevicePointer);
            }
        }
        finally
        {
            allocated.ForEach(static x => x.Dispose());
        }

        var end = Workspace.GetMemoryStatistics();
        Assert.Equal(s_a + s_b + s_c + s_d, value);
        Assert.Equal(4, pointers.Count);
        Assert.Equal((start.LiveBuffers, start.DeferredBuffers), (end.LiveBuffers, end.DeferredBuffers));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void GraphDispose_ReturnsDeferredBuffersToThePool()
    {
        // The graph gives the buffers freed during its capture back to the pool when it is disposed (G4, J8).
        // mutant: GraphHandles.Destroy without ReturnDeferred (DeferredBuffers does not come back)
        var start = Workspace.GetMemoryStatistics();
        var graph = (((GpuBigIntExpr)_a + _b) + _c).CompileToGraph(Workspace);
        var compiled = Workspace.GetMemoryStatistics();
        graph.Dispose();
        var disposed = Workspace.GetMemoryStatistics();

        Assert.True(compiled.DeferredBuffers > start.DeferredBuffers, $"deferred {compiled.DeferredBuffers}");
        Assert.Equal(start.DeferredBuffers, disposed.DeferredBuffers);
        Assert.True(disposed.PooledBuffers - compiled.PooledBuffers >= compiled.DeferredBuffers - start.DeferredBuffers);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void WorkspaceDispose_FreesTheBuffersOfALeftGraph()
    {
        // A graph that is never disposed keeps its buffers until the workspace is disposed, which frees them (the last
        // resort of J8); disposing the graph afterwards frees nothing twice (G5).
        // mutant: DefaultGpuMemoryManager.Dispose does not free the deferred buffers (DeferredBuffers stays above 0)
        // mutant: ReturnDeferred without the TryRemove (the late graph Dispose frees again)
        var workspace = new GpuWorkspace(64, GpuExecutionEngine.GSharpAot);
        var a = Create(workspace, s_a);
        var b = Create(workspace, s_b);
        var c = Create(workspace, s_c);
        var graph = (((GpuBigIntExpr)a + b) + c).CompileToGraph(workspace);
        var compiled = workspace.GetMemoryStatistics();

        workspace.Dispose();
        var afterWorkspace = workspace.GetMemoryStatistics();
        graph.Dispose();
        var afterGraph = workspace.GetMemoryStatistics();

        Assert.True(compiled.DeferredBuffers > 0, $"deferred {compiled.DeferredBuffers}");
        Assert.Equal((0, 0, 0), (afterWorkspace.DeferredBuffers, afterWorkspace.LiveBuffers, afterWorkspace.PooledBuffers));
        Assert.Equal(afterWorkspace, afterGraph);
        Assert.Equal(afterWorkspace.DriverAllocations, afterWorkspace.DriverFrees);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void WorkspaceDispose_AfterAGraphWithReuse_FreesEachBufferOnce()
    {
        // In ((a + b) + c) + d the capture takes a deferred buffer again for the result. Disposing the graph, the
        // operands and the workspace must give every driver allocation back exactly once: a buffer left in the deferred
        // set by mistake would be freed by the workspace a second time (cuMemFree_v2 does not reject that).
        // mutant: DefaultGpuMemoryManager.Allocate without `_deferred.TryRemove(reused, out _)` (DriverFrees 7, allocations 6)
        var workspace = new GpuWorkspace(64, GpuExecutionEngine.GSharpAot);
        var a = Create(workspace, s_a);
        var b = Create(workspace, s_b);
        var c = Create(workspace, s_c);
        var d = Create(workspace, s_d);
        var graph = ((((GpuBigIntExpr)a + b) + c) + d).CompileToGraph(workspace);
        graph.Execute();

        graph.Dispose();
        a.Dispose();
        b.Dispose();
        c.Dispose();
        d.Dispose();
        workspace.Dispose();
        var end = workspace.GetMemoryStatistics();

        Assert.Equal((end.DriverAllocations, 0), (end.DriverFrees, end.DeferredBuffers));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CompileToGraph_TakesTheExpression()
    {
        // The graph owns the expression it was compiled from (G6): evaluating or compiling it again while the graph is
        // alive is an error, because the graph replays the expression's buffers.
        // mutant: CompileToGraph without registering the root node with the graph
        var expression = (GpuBigIntExpr)_a + _b;
        using var graph = expression.CompileToGraph(Workspace);

        Assert.Throws<InvalidOperationException>(() => expression.Evaluate(Workspace));
        Assert.Throws<InvalidOperationException>(() => expression.CompileToGraph(Workspace));
        Assert.Throws<InvalidOperationException>(() => expression.EvaluateWithCudaGraph(Workspace));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Execute_AfterAnOperandIsFreed_Throws()
    {
        // The graph records raw pointers; a launch after an operand or the target was freed would read or write memory
        // that may belong to someone else, so it throws instead (G7).
        // mutant: GraphHandles without the liveness check before the launch
        var left = Create(Workspace, s_a);
        using var graph = ((GpuBigIntExpr)left + _b).CompileToGraph(Workspace);
        left.Dispose();
        Assert.Throws<ObjectDisposedException>(graph.Execute);

        // A sum is one bit wider than its operands, so its target has one word more
        var target = new GpuBigUInt(Workspace, Words + 1);
        using var targetGraph = ((GpuBigIntExpr)_a + _b).CompileToGraph(Workspace, target);
        target.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { _ = targetGraph.ExecuteAsync(); });
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void UserCapture_FreedBuffer_IsParkedUntilWorkspaceDispose()
    {
        // A capture the user starts on the workspace stream (not CompileToGraph) has no deferral session; a buffer freed
        // while it runs may be replayed by the user's graph, so the manager parks it instead of pooling it, and only the
        // workspace disposal frees it.
        // mutant: DefaultGpuMemoryManager.TryDefer returns false for a capture it did not start (the buffer is pooled and
        // the next allocation of its size receives it)
        var workspace = new GpuWorkspace(64, GpuExecutionEngine.GSharpAot);
        var buffer = new GpuBigUInt(workspace, Words);
        var pointer = buffer.DevicePointer;
        var start = workspace.GetMemoryStatistics();
        var provider = workspace.Provider;
        GpuMemoryStatistics duringCapture;

        provider.BeginCapture(workspace.Stream);
        try
        {
            buffer.Dispose();
            duringCapture = workspace.GetMemoryStatistics();
        }
        finally
        {
            provider.DestroyGraph(provider.EndCapture(workspace.Stream), IntPtr.Zero);
        }

        IntPtr nextPointer;
        using (var next = new GpuBigUInt(workspace, Words))
        {
            nextPointer = next.DevicePointer;
        }

        var beforeDispose = workspace.GetMemoryStatistics();
        workspace.Dispose();
        var afterDispose = workspace.GetMemoryStatistics();

        Assert.Equal(
            (start.DeferredBuffers + 1, start.PooledBuffers),
            (duringCapture.DeferredBuffers, duringCapture.PooledBuffers)
        );
        Assert.NotEqual(pointer, nextPointer);
        Assert.Equal(start.DeferredBuffers + 1, beforeDispose.DeferredBuffers);
        Assert.Equal(
            (0, 0, afterDispose.DriverAllocations),
            (afterDispose.DeferredBuffers, afterDispose.LiveBuffers, afterDispose.DriverFrees)
        );
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Deferral_IsUsedOnlyByTheCapturingThread()
    {
        // While a capture runs, another thread that frees a buffer of the workspace is not part of the capture: its
        // buffer goes to the shared pool, not to the graph. The capturing thread's own free is deferred.
        // mutant: CaptureSessionSlot.cs:Current `session.ThreadId == Environment.CurrentManagedThreadId` removed from
        // Current (the other thread's free is deferred)
        var manager = (DefaultGpuMemoryManager)Workspace.MemoryManager;
        var deferral = manager.Sessions.Begin();
        var start = Workspace.GetMemoryStatistics();
        GpuMemoryStatistics afterOtherThread;
        GpuMemoryStatistics afterOwn;
        try
        {
            var other = new Thread(() =>
            {
                using var scope = new GpuKernelLoader.CudaContextScope();
                var buffer = new GpuBigUInt(Workspace, Words);
                buffer.Dispose();
            });
            other.Start();
            other.Join();
            afterOtherThread = Workspace.GetMemoryStatistics();

            var own = new GpuBigUInt(Workspace, Words);
            own.Dispose();
            afterOwn = Workspace.GetMemoryStatistics();
        }
        finally
        {
            manager.ReturnDeferred(manager.Sessions.End(deferral).Buffers);
        }

        Assert.Equal(
            (start.DeferredBuffers, start.DeferredBuffers + 1, start.DeferredBuffers),
            (afterOtherThread.DeferredBuffers, afterOwn.DeferredBuffers, Workspace.GetMemoryStatistics().DeferredBuffers)
        );
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CaptureFailure_ReturnsEverythingItLeased()
    {
        // A modulo reads from the device, which a capture cannot record; it refuses the capture before the read, so the
        // capture fails after the warm-up succeeded and after the addition below it was recorded. The failure path
        // ends the capture and gives back every buffer it deferred (G8), and rethrows the original exception.
        // mutant: CompileToGraph without ReturnDeferred on the failure path (DeferredBuffers stays above 0)
        // The workspace uses the shared context: kernels launched in an isolated context would leave function handles
        // of a destroyed context behind for the next test.
        var start = Workspace.GetMemoryStatistics();

        var error = Assert.ThrowsAny<Exception>(
            () => ((((GpuBigIntExpr)_a + _b) % _c) + _a).CompileToGraph(Workspace));
        var failed = Workspace.GetMemoryStatistics();

        // Nothing invalidated the capture, so ending it succeeds and the original exception is rethrown (the branch
        // where the cleanup fails too is CaptureFailure_WhoseCleanupFailsToo_ReportsBoth)
        Assert.IsType<NotSupportedException>(error);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));

        // The stream is usable again after the failed capture
        using var sum = ((GpuBigIntExpr)_a + _b).Evaluate(Workspace);
        Assert.Equal(s_a + s_b, Read(sum));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CaptureFailure_WhoseCleanupFailsToo_ReportsBoth()
    {
        // No expression reads from the device during a capture any more, so the read is made here: a host read on the
        // capturing stream fails and invalidates the capture, and ending the capture then fails too. The failure path
        // still gives back every buffer it deferred, and reports the original exception first, then the cleanup
        // failure, in one AggregateException.
        // mutant: AbortCapture without ThrowIfCleanupFailed (no AggregateException; the caller rethrows the original)
        var start = Workspace.GetMemoryStatistics();
        var manager = (DefaultGpuMemoryManager)Workspace.MemoryManager;
        var deferral = manager.Sessions.Begin();
        Workspace.Provider.BeginCapture(Workspace.Stream);

        var original = Record.Exception(
            () => Workspace.Provider.ReadWord(_a.Value.DevicePointer, 0, Workspace.Stream));
        Assert.NotNull(original);

        var error = Assert.Throws<AggregateException>(
            () => GpuBigIntExpr.AbortCapture(Workspace, manager, deferral, original));
        var failed = Workspace.GetMemoryStatistics();

        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Same(original, error.InnerExceptions[0]);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));

        // The stream is usable again after the failed capture
        using var sum = ((GpuBigIntExpr)_a + _b).Evaluate(Workspace);
        Assert.Equal(s_a + s_b, Read(sum));
    }

    private static void AddOwned(List<GpuBigUInt> allocated, [TakesOwnership] GpuBigUInt item) => allocated.Add(item);

    private static GpuBigInt Create(GpuWorkspace workspace, BigInteger value) =>
        new(GpuBigUInt.FromBigInteger(workspace, value, Words), false);

    private static BigInteger Read(GpuBigIntView value) => value.Value.ToBigInteger(value.IsNegative);

    // A view cannot be captured by a lambda, so Assert.Throws cannot read it
    private static bool ResultThrowsAfterDispose(GpuBigIntExecutableGraph graph)
    {
        try
        {
            _ = graph.Result.Value.DevicePointer;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }
}
