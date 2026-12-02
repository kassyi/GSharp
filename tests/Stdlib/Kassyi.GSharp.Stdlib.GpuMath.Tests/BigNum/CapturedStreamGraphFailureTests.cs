#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Failure-path tests of <see cref="CapturedStreamGraph"/> (a body that throws, a capture that cannot end, a graph that
/// cannot be instantiated or destroyed): every deferred buffer must come back and the original error must reach the
/// caller. Shares the fixture and the helpers of the other part of this class.
/// </summary>
public sealed partial class CapturedStreamGraphTests
{
    // mutant: CapturedStreamGraph.cs:ReleaseCaptured
    // `RunCleanupStep((manager, captured), static s => s.manager.ReturnDeferred(s.captured.Buffers),` -> omitted
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_BodyThrowsAfterFreeingTemp_AbortsAndReturnsDeferredBuffers()
    {
        var start = Workspace.GetMemoryStatistics();
        var expected = new InvalidOperationException("Simulated capture failure.");

        var actual = Assert.Throws<InvalidOperationException>(() => CaptureThrowingWithTemp(expected));
        var failed = Workspace.GetMemoryStatistics();

        Assert.Same(expected, actual);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));

        WriteWords(_a, 11);
        WriteWords(_b, 31);
        Workspace.Provider.Add(Workspace, _a, _b, _result);
        Workspace.Provider.SynchronizeStream(Workspace.Stream);
        Assert.Equal(new BigInteger(42), _result.ToBigInteger());
    }

    // mutant: CapturedStreamGraph.cs:AbortCapture
    // `ThrowIfCleanupFailed("CUDA graph capture failed, and so did its cleanup.", original, cleanupErrors);`
    // -> omitted
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_BodyInvalidatesStreamAndThrows_ThrowsAggregateException()
    {
        var start = Workspace.GetMemoryStatistics();
        Exception? original = null;

        var error = Assert.Throws<AggregateException>(() =>
            CapturedStreamGraph.Capture(Workspace, () =>
            {
                using (var temp = new GpuBigUInt(Workspace, Words))
                {
                    Workspace.Provider.CopyDeviceToDevice(_result.DevicePointer, temp.DevicePointer, Words,
                        Workspace.Stream);
                }

                try
                {
                    Workspace.Provider.ReadWord(_a.DevicePointer, 0, Workspace.Stream);
                }
                catch (Exception ex)
                {
                    original = ex;
                    throw;
                }
            }));
        var failed = Workspace.GetMemoryStatistics();

        Assert.NotNull(original);
        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Same(original, error.InnerExceptions[0]);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));

        WriteWords(_a, 19);
        WriteWords(_b, 23);
        Workspace.Provider.Add(Workspace, _a, _b, _result);
        Workspace.Provider.SynchronizeStream(Workspace.Stream);
        Assert.Equal(new BigInteger(42), _result.ToBigInteger());
    }

    // mutant: CapturedStreamGraph.cs:AbortCapture
    // `ThrowIfCleanupFailed("CUDA graph capture failed, and so did its cleanup.", original, cleanupErrors);`
    // -> omitted
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_BodyThrowsAndEndingTheCaptureFails_ThrowsAggregateException()
    {
        var start = Workspace.GetMemoryStatistics();
        var original = new InvalidOperationException("Simulated capture failure.");
        var cleanupError = new InvalidOperationException("Simulated end-capture failure.");
        var observer = new ObservingGraphProvider(Workspace) { EndCaptureException = cleanupError };

        var error = Assert.Throws<AggregateException>(() => CaptureThrowingWithTemp(original, observer));
        var failed = Workspace.GetMemoryStatistics();

        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Same(original, error.InnerExceptions[0]);
        Assert.Same(cleanupError, error.InnerExceptions[1]);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));
    }

    // ReleaseAfterFailure must destroy the partial graph and return deferred buffers when InstantiateGraph throws.
    // mutant: CapturedStreamGraph.cs:ReleaseCaptured
    // `RunCleanupStep((graphProvider, graph), static s => s.graphProvider.DestroyGraph(s.graph, IntPtr.Zero),`
    // -> omitted (DestroyCallCount stays 0)
    // mutant: CapturedStreamGraph.cs:ReleaseCaptured
    // `RunCleanupStep((manager, captured), static s => s.manager.ReturnDeferred(s.captured.Buffers),`
    // -> omitted (DeferredBuffers stays high)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_InstantiateGraphThrows_DestroysGraphAndReturnsDeferredBuffers()
    {
        var start = Workspace.GetMemoryStatistics();
        var expected = new InvalidOperationException("Simulated instantiate failure.");
        var observer = new ObservingGraphProvider(Workspace) { InstantiateException = expected };

        var actual = Assert.Throws<InvalidOperationException>(() => CaptureWithTempCopy(observer));
        var failed = Workspace.GetMemoryStatistics();

        Assert.Same(expected, actual);
        Assert.NotEqual(IntPtr.Zero, observer.LastCapturedGraph);
        Assert.Equal(observer.LastCapturedGraph, observer.DestroyedGraph);
        Assert.Equal(1, observer.DestroyCallCount);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));
    }

    // When both InstantiateGraph and DestroyGraph throw, ReleaseAfterFailure must still return deferred buffers and
    // combine both exceptions into an AggregateException with the original first.
    // mutant: CapturedStreamGraph.cs:ReleaseAfterFailure
    // `ThrowIfCleanupFailed("Creating the CUDA graph failed, and so did its cleanup.", original, cleanupErrors);`
    // -> omitted (only original InvalidOperationException is thrown)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_InstantiateAndDestroyThrow_ThrowsAggregateExceptionAndReturnsDeferredBuffers()
    {
        var start = Workspace.GetMemoryStatistics();
        var original = new InvalidOperationException("Simulated instantiate failure.");
        var cleanupError = new InvalidOperationException("Simulated destroy failure.");
        var observer = new ObservingGraphProvider(Workspace)
        {
            InstantiateException = original,
            DestroyException = cleanupError,
        };

        var error = Assert.Throws<AggregateException>(() => CaptureWithTempCopy(observer));
        var failed = Workspace.GetMemoryStatistics();

        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Same(original, error.InnerExceptions[0]);
        Assert.Same(cleanupError, error.InnerExceptions[1]);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));
    }

    // When EndCapture throws, RecordStream must release deferred buffers via ReleaseAfterFailure without leaking.
    // mutant: CapturedStreamGraph.cs:EndRecording
    // `ReleaseAfterFailure(manager, graphProvider, manager.Sessions.End(deferral), graph, original);`
    // -> omitted (deferral stays active and DeferredBuffers leaks)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Capture_EndCaptureThrows_ReturnsDeferredBuffersAndRestoresWorkspace()
    {
        var start = Workspace.GetMemoryStatistics();
        var expected = new InvalidOperationException("Simulated end-capture failure.");
        var observer = new ObservingGraphProvider(Workspace) { EndCaptureException = expected };

        var actual = Assert.Throws<InvalidOperationException>(() => CaptureWithTempCopy(observer));
        var failed = Workspace.GetMemoryStatistics();

        Assert.Same(expected, actual);
        Assert.Equal(0, observer.DestroyCallCount);
        Assert.Equal((start.DeferredBuffers, start.LiveBuffers), (failed.DeferredBuffers, failed.LiveBuffers));

        WriteWords(_a, 17);
        WriteWords(_b, 25);
        Workspace.Provider.Add(Workspace, _a, _b, _result);
        Workspace.Provider.SynchronizeStream(Workspace.Stream);
        Assert.Equal(new BigInteger(42), _result.ToBigInteger());
    }

    private sealed class ObservingGraphProvider(GpuWorkspace workspace) : IGpuGraphProvider
    {
        private readonly IGpuGraphProvider _inner = workspace.Provider;

        public Exception? EndCaptureException { get; set; }

        public Exception? InstantiateException { get; set; }

        public Exception? DestroyException { get; set; }

        public IntPtr LastCapturedGraph { get; private set; }

        public IntPtr DestroyedGraph { get; private set; }

        public int DestroyCallCount { get; private set; }

        public IntPtr DestroyCurrentContext { get; private set; }

        public int DeferredDuringDestroy { get; private set; }

        public void BeginCapture(IntPtr stream) => _inner.BeginCapture(stream);

        public IntPtr EndCapture(IntPtr stream)
        {
            var graph = _inner.EndCapture(stream);
            LastCapturedGraph = graph;
            if (EndCaptureException is not null)
            {
                if (graph != IntPtr.Zero)
                {
                    _inner.DestroyGraph(graph, IntPtr.Zero);
                }

                throw EndCaptureException;
            }

            return graph;
        }

        public IntPtr InstantiateGraph(IntPtr graph) =>
            InstantiateException is not null ? throw InstantiateException : _inner.InstantiateGraph(graph);

        public void LaunchGraph(IntPtr graphExec, IntPtr stream) => _inner.LaunchGraph(graphExec, stream);

        public void DestroyGraph(IntPtr graph, IntPtr graphExec)
        {
            CudaDriverApi.cuCtxGetCurrent(out var current);
            DestroyCurrentContext = current;
            DeferredDuringDestroy = workspace.GetMemoryStatistics().DeferredBuffers;
            DestroyedGraph = graph;
            DestroyCallCount++;
            _inner.DestroyGraph(graph, graphExec);
            if (DestroyException is not null)
            {
                throw DestroyException;
            }
        }
    }
}
