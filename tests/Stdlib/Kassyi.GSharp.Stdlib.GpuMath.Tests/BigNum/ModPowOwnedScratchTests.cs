#nullable enable
using Xunit.Abstractions;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The zero-sync ModPow ladder owns the NTT scratch of its products: a captured step has no lease and no return of
/// it, the value of every ModPow does not depend on what the scratch held before, and the scratch is released with the
/// ladder.
/// </summary>
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class ModPowOwnedScratchTests(ITestOutputHelper output)
{
    private const uint PoisonWord = 0xFFFFFFFFu;

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(2048)]
    [InlineData(8192)]
    public void ProductSteps_CapturedIntoAGraph_LeaseNothingFromThePool(int modulusBits)
    {
        CudaCapability.EnsureGpuAvailable();
        var numWords = modulusBits / 32;
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        using var fixture = LadderFixture.Create(workspace, modulusBits, 0, 17);
        using var buffers = ModPowZeroSyncController.PrepareLadder(fixture.Base, fixture.Mod);

        // Coverage witness: the observer sees the pool traffic of a captured product that rents its scratch (the
        // multiply scratch is 10 buffers, the square scratch 7), so a count of zero below is not a blind observer.
        using var left = new GpuBigUInt(workspace, 2 * numWords);
        using var right = new GpuBigUInt(workspace, 2 * numWords);
        using var product = new GpuBigUInt(workspace, 4 * numWords);
        var rentedMultiply = CaptureStep(workspace, () => GpuBigIntMath.Mul(left, right, product));
        var rentedSquare = CaptureStep(workspace, () => GpuBigIntMath.Mul(left, left, product));
        Assert.True(rentedMultiply.Leases > 0 && rentedSquare.Leases > 0,
            $"The observer saw {rentedMultiply.Leases} and {rentedSquare.Leases} leases of rented NTT scratch.");

        // The product half of each step takes nothing from the pool.
        // mutant: ModPowZeroSyncController.cs:MultiplyProduct `if (_productScratch is { } scratch)`
        // -> `if (false)` (the product rents its scratch again)
        // mutant: ModPowZeroSyncController.cs:SquareProduct `if (_productScratch is { } scratch)`
        // -> `if (false)`
        var multiplyProduct = CaptureStep(workspace, buffers.MultiplyProduct);
        var squareProduct = CaptureStep(workspace, buffers.SquareProduct);
        var multiplyStep = CaptureStep(workspace, buffers.Multiply);
        var squareStep = CaptureStep(workspace, buffers.Square);

        output.WriteLine(
            $"{modulusBits} bits: rented multiply {rentedMultiply}, rented square {rentedSquare}, " +
            $"owned multiply product {multiplyProduct}, owned square product {squareProduct}, " +
            $"multiply step {multiplyStep}, square step {squareStep}");
        Assert.Equal(0, multiplyProduct.Leases);
        Assert.Equal(0, multiplyProduct.Releases);
        Assert.Equal(0, squareProduct.Leases);
        Assert.Equal(0, squareProduct.Releases);

        // The step itself still leases what ReduceZeroSync rents; the product adds none to it.
        Assert.Equal(multiplyStep.Leases, multiplyStep.Releases);
        Assert.Equal(squareStep.Leases, squareStep.Releases);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2048)]
    [InlineData(8192)]
    [InlineData(16384)]
    [InlineData(32768)]
    public void PlainLadder_ScratchPoisonedBetweenSteps_MatchesBigInteger(int modulusBits)
    {
        CudaCapability.EnsureGpuAvailable();
        var numWords = modulusBits / 32;
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        using var fixture = LadderFixture.Create(workspace, modulusBits, 0, modulusBits);
        var exponent = (BigInteger.One << 20) - 1 + (BigInteger.One << 26);
        var expected = BigInteger.ModPow(fixture.BaseValue, exponent, fixture.ModValue);

        using var buffers = ModPowZeroSyncController.PrepareLadder(fixture.Base, fixture.Mod);
        Assert.NotNull(buffers.ProductScratch);

        // The plain ladder in the order of WalkLadder (low bit first, a multiply for a set bit, then a square), with
        // every owned NTT buffer filled with 0xFFFFFFFF after each step. Unlike WalkLadder, the loop also squares
        // after the top bit and once more; those squares change only the base, not the result. Every buffer of the
        // scratch is poisoned: the operand transforms (A and B per prime), the transposition targets (one per prime)
        // and the block carries. None is left out; each is written in full or its stale words are read as zero
        // padding, which is what a dirty buffer would break. The product buffer and the reduction temporaries are
        // not NTT scratch and are not poisoned here.
        // mutant: Ntt35CarryKernels.cu.cs:ExecuteUnpack35Tiled32x32 `StoreLimb35(operand, dstIdx, val);` ->
        // `if (val != 0UL) { StoreLimb35(...); }` (the zero padding is left to what the buffer held; 8192 bits and up)
        for (var bit = 0; bit <= exponent.GetBitLength(); bit++)
        {
            if (!((exponent >> bit) & BigInteger.One).IsZero)
            {
                buffers.Multiply();
                Poison(workspace, buffers);
            }

            buffers.Square();
            Poison(workspace, buffers);
        }

        using var result = new GpuBigUInt(workspace, numWords);
        result.CopyFrom(buffers.TempResult, numWords: numWords);
        Assert.True(expected == result.ToBigInteger(), $"{modulusBits} bits mismatch");
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2048)]
    [InlineData(8192)]
    [InlineData(16384)]
    [InlineData(32768)]
    public void GraphLadder_AlternatingMultiplyAndSquareGraphsWithPoisonedScratch_MatchesBigInteger(int modulusBits)
    {
        CudaCapability.EnsureGpuAvailable();
        var numWords = modulusBits / 32;
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        using var fixture = LadderFixture.Create(workspace, modulusBits, 0, modulusBits + 1);

        // Loads the kernels; a capture may not load modules.
        using (var warm = new GpuBigUInt(workspace, numWords))
        using (var warmExponent = fixture.Exponent(BigInteger.One << 40))
        {
            GpuBigIntDivRem.ModPow(fixture.Base, warmExponent, fixture.Mod, warm);
        }

        // Every bit set: the multiply graph and the square graph run alternately for the whole ladder.
        var exponent = (BigInteger.One << 64) - 1;
        var expected = BigInteger.ModPow(fixture.BaseValue, exponent, fixture.ModValue);
        using var buffers = ModPowZeroSyncController.PrepareLadder(fixture.Base, fixture.Mod);
        Assert.True(CapturedStreamGraph.TryCapture(workspace, buffers.Multiply, out var multiplyGraph));
        using (multiplyGraph)
        {
            Assert.True(CapturedStreamGraph.TryCapture(workspace, buffers.Square, out var squareGraph));
            using (squareGraph)
            {
                for (var bit = 0; bit < 64; bit++)
                {
                    multiplyGraph.Launch();
                    Poison(workspace, buffers);
                    squareGraph.Launch();
                    Poison(workspace, buffers);
                }
            }
        }

        using var result = new GpuBigUInt(workspace, numWords);
        result.CopyFrom(buffers.TempResult, numWords: numWords);
        Assert.True(expected == result.ToBigInteger(), $"{modulusBits} bits mismatch");
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2048)]
    [InlineData(8192)]
    [InlineData(16384)]
    [InlineData(32768)]
    public void ModPow_AllBitsSetExponent_ReplaysAlternatingGraphsAndMatchesBigInteger(int modulusBits)
    {
        CudaCapability.EnsureGpuAvailable();
        var numWords = modulusBits / 32;
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        using var fixture = LadderFixture.Create(workspace, modulusBits, 0, modulusBits + 2);
        var exponent = (BigInteger.One << 64) - 1;
        var expected = BigInteger.ModPow(fixture.BaseValue, exponent, fixture.ModValue);

        using var gpuExponent = GpuBigUInt.FromBigInteger(workspace, exponent, 2);
        using var result = new GpuBigUInt(workspace, numWords);
        var launchesBefore = workspace.ModPowGraphLaunches;
        GpuBigIntDivRem.ModPow(fixture.Base, gpuExponent, fixture.Mod, result);

        // 64 set bits: 64 multiplies and 63 squares (none after the top bit), 127 steps, the first eager, the rest
        // graph launches.
        Assert.Equal(126L, workspace.ModPowGraphLaunches - launchesBefore);
        Assert.True(expected == result.ToBigInteger(), $"{modulusBits} bits mismatch");
        workspace.ThrowIfDeviceErrors();
    }

    public static TheoryData<int, int, ModulusKind, uint> ValueCases()
    {
        var data = new TheoryData<int, int, ModulusKind, uint>();
        foreach (var words in new[] { 40, 70 })
        {
            foreach (var leadingZeroBits in new[] { 0, 31 })
            {
                foreach (var kind in Enum.GetValues<ModulusKind>())
                {
                    foreach (var exponent in new[] { 0u, 1u, 0xB5u })
                    {
                        data.Add(words, leadingZeroBits, kind, exponent);
                    }
                }
            }
        }

        return data;
    }

    public enum ModulusKind
    {
        Random,
        PowerOfTwoPlusOne,
        BaseAboveModulus
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ValueCases))]
    public void ModPow_LeadingZeroBitsAndSpecialOperands_MatchesBigInteger(
        int words, int leadingZeroBits, ModulusKind kind, uint exponent)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
        var random = new Random(9100 + words * 7 + leadingZeroBits * 3 + (int)kind * 101 + (int)exponent);
        var bits = words * 32 - leadingZeroBits;
        var modValue = kind == ModulusKind.PowerOfTwoPlusOne
            ? (BigInteger.One << (bits - 1)) + 1
            : RandomWithBitLength(random, bits) | BigInteger.One;
        var baseValue = kind == ModulusKind.BaseAboveModulus
            ? (BigInteger.One << (words * 32)) - 1
            : RandomWithBitLength(random, words * 32) % modValue;
        Assert.Equal(bits, modValue.GetBitLength());
        var expected = BigInteger.ModPow(baseValue, exponent, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, words);
        using var gpuExponent = GpuBigUInt.FromBigInteger(workspace, exponent, 1);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, words);
        using var result = new GpuBigUInt(workspace, words);
        GpuBigIntDivRem.ModPow(gpuBase, gpuExponent, gpuMod, result);

        Assert.True(expected == result.ToBigInteger(),
            $"words {words}, lz {leadingZeroBits}, {kind}, e {exponent}: "
            + $"expected {expected}, actual {result.ToBigInteger()}");
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void LadderBuffers_Disposed_ReleasesTheScratchWithTheLadder()
    {
        CudaCapability.EnsureGpuAvailable();
        const int ModulusBits = 2048;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
        using var fixture = LadderFixture.Create(workspace, ModulusBits, 0, 5);
        var before = workspace.GetMemoryStatistics();

        int scratchBuffers;
        int duringLife;
        {
            using var buffers = ModPowZeroSyncController.PrepareLadder(fixture.Base, fixture.Mod);
            scratchBuffers = CountBuffers(buffers.ProductScratch);
            duringLife = workspace.GetMemoryStatistics().LiveBuffers;
        }

        var after = workspace.GetMemoryStatistics();

        // The ladder holds its result, base, reciprocal, product, quotient and remainder, and the scratch buffers of
        // its products; all of them are released with it.
        // mutant: ModPowZeroSyncController.cs:Dispose `if (_productScratch != null)` ->
        // `if (_productScratch != null && NumWords < 0)` (removing the call instead is stopped by GSH0022)
        Assert.Equal(before.LiveBuffers + 6 + scratchBuffers, duringLife);
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        Assert.Equal(before.LiveWords, after.LiveWords);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void LadderBuffers_ScratchAllocationFails_ReleasesTheBuffersMadeBefore()
    {
        CudaCapability.EnsureGpuAvailable();

        // 4 * numWords is 4 words above the 2^24-word NTT product limit, so the scratch, allocated after the
        // product, quotient and remainder buffers (4 * numWords words each), throws. The memory manager has no fault
        // injection, so this real limit is the failure; the arguments stay with the caller and are small.
        const int NumWords = (1 << 22) + 1;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
        using var tempResult = new GpuBigUInt(workspace, 1);
        using var tempBase = new GpuBigUInt(workspace, 1);
        using var modulus = new GpuBigUInt(workspace, 1);
        using var reciprocal = new GpuBigUInt(workspace, 1);
        var before = workspace.GetMemoryStatistics();

        // mutant: ModPowZeroSyncController.cs:LadderBuffers catch `tempR.Dispose();` -> removed
        Assert.Throws<ArgumentException>(() => new ModPowZeroSyncController.LadderBuffers(
            tempResult, tempBase, modulus, reciprocal, targetBits: 0, aActualWords: 4 * NumWords, numWords: NumWords));

        var after = workspace.GetMemoryStatistics();
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        Assert.Equal(before.LiveWords, after.LiveWords);
        workspace.ThrowIfDeviceErrors();
    }

    private static int CountBuffers(Ntt35ConvolutionLauncher.NttProductScratch? scratch)
    {
        Assert.NotNull(scratch);
        return scratch.OperandA.Length + scratch.OperandB.Length + scratch.TmpBufs.Length + 1;
    }

    // A random value of exactly the given bit length (the top bit set), for bit counts that are not whole bytes.
    private static BigInteger RandomWithBitLength(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        var value = new BigInteger(bytes) & ((BigInteger.One << bits) - 1);
        return value | (BigInteger.One << (bits - 1));
    }

    private static void Poison(GpuWorkspace workspace, ModPowZeroSyncController.LadderBuffers buffers) =>
        Poison(workspace, buffers.ProductScratch);

    private static void Poison(GpuWorkspace workspace, Ntt35ConvolutionLauncher.NttProductScratch? scratch)
    {
        Assert.NotNull(scratch);
        foreach (var buffer in scratch.OperandA
                     .Concat(scratch.OperandB)
                     .Concat(scratch.TmpBufs)
                     .Append(scratch.BlockCarries))
        {
            if (buffer.NumWords == 0)
            {
                continue;
            }

            var words = new uint[buffer.NumWords];
            Array.Fill(words, PoisonWord);
            workspace.Provider.CopyHostToDevice(buffer.DevicePointer, words, words.Length, workspace.Stream);
        }
    }

    // The leases and returns the memory manager saw while body was recorded into a graph, and the graph's nodes.
    private static StepTraffic CaptureStep(GpuWorkspace workspace, Action body)
    {
        var manager = (DefaultGpuMemoryManager)workspace.MemoryManager;
        var observer = new CountingObserver();
        var graphProvider = new NodeCountingGraphProvider(workspace.Provider);
        manager.Observer = observer;
        try
        {
            Assert.True(CapturedStreamGraph.TryCapture(workspace, body, graphProvider, out var graph));
            graph.Dispose();
        }
        finally
        {
            manager.Observer = null;
        }

        return new StepTraffic(observer.Leases, observer.Releases, graphProvider.Nodes);
    }

    private readonly record struct StepTraffic(int Leases, int Releases, long Nodes)
    {
        public override string ToString() => $"[leases {Leases}, releases {Releases}, nodes {Nodes}]";
    }

    private sealed class CountingObserver : IGpuMemoryObserver
    {
        public int Leases { get; private set; }

        public int Releases { get; private set; }

        public void Leased(IntPtr pointer, int numWords) => Leases++;

        public void Released(IntPtr pointer, int numWords) => Releases++;
    }

    private sealed class NodeCountingGraphProvider(IGpuGraphProvider inner) : IGpuGraphProvider
    {
        public long Nodes { get; private set; }

        public void BeginCapture(IntPtr stream) => inner.BeginCapture(stream);

        public IntPtr EndCapture(IntPtr stream)
        {
            var graph = inner.EndCapture(stream);
            if (graph != IntPtr.Zero)
            {
                nuint count = 0;
                CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref count));
                Nodes = (long)count;
            }

            return graph;
        }

        public IntPtr InstantiateGraph(IntPtr graph) => inner.InstantiateGraph(graph);

        public void LaunchGraph(IntPtr graphExec, IntPtr stream) => inner.LaunchGraph(graphExec, stream);

        public void DestroyGraph(IntPtr graph, IntPtr graphExec) => inner.DestroyGraph(graph, graphExec);
    }

    // A full-width odd modulus and a base below it, uploaded in numWords words.
    private sealed class LadderFixture : IDisposable
    {
        private readonly GpuWorkspace _workspace;

        private LadderFixture(GpuWorkspace workspace, BigInteger baseValue, BigInteger modValue, GpuBigUInt gpuBase,
            GpuBigUInt gpuMod)
        {
            _workspace = workspace;
            BaseValue = baseValue;
            ModValue = modValue;
            Base = gpuBase;
            Mod = gpuMod;
        }

        public BigInteger BaseValue { get; }

        public BigInteger ModValue { get; }

        public GpuBigUInt Base { get; }

        public GpuBigUInt Mod { get; }

        public static LadderFixture Create(GpuWorkspace workspace, int modulusBits, int leadingZeroBits, int seed)
        {
            var random = new Random(8800 + seed);
            var numWords = modulusBits / 32;
            var modValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, modulusBits - leadingZeroBits) |
                           BigInteger.One;
            var baseValue = ZeroSyncOperands.GenerateFullWidthBigInteger(random, modulusBits) % modValue;
            GpuBigUInt gpuBase = default;
            try
            {
                gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
                var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
                return new LadderFixture(workspace, baseValue, modValue, gpuBase, gpuMod);
            }
            catch
            {
                gpuBase.Dispose();
                throw;
            }
        }

        public GpuBigUInt Exponent(BigInteger value) => GpuBigUInt.FromBigInteger(_workspace, value, 2);

        public void Dispose()
        {
            Mod.Dispose();
            Base.Dispose();
        }
    }
}
