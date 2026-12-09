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

    // The graph of a step at 2048 and 8192 bits (every product on the one-row NTT path, m <= 512): a square is 3
    // kernels for x² (unpack, fused transform, resolve), 4 for h·r and 4 for q·M (unpack, right transform, fused
    // transform, resolve), 1 subtraction and 1 correction, 13 kernels, and the copy of the remainder into the base (1
    // device-to-device copy), 14 nodes. A multiply has 4 kernels for x·y: 15 nodes. At 16384 and 32768 bits the
    // products take the six-step path; their counts are only written to the output. 0 means not fixed.
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(2048, 14, 15)]
    [InlineData(8192, 14, 15)]
    [InlineData(16384, 0, 0)]
    [InlineData(32768, 0, 0)]
    public void LadderSteps_CapturedIntoAGraph_LeaseNothingAndHaveFixedNodes(
        int modulusBits, int squareNodes, int multiplyNodes)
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

        // A whole step, its products and its reduction, takes nothing from the pool and returns nothing to it.
        // mutant: NWordBarrettLadder.cs:MultiplyProduct
        // `Ntt35ConvolutionLauncher.Multiply(Workspace, _tempResult, _tempBase, _product, _productScratch)`
        // -> `GpuBigIntMath.Mul(_tempResult, _tempBase, _product)` (the product rents its scratch again)
        // mutant: NWordBarrettLadder.cs:SquareProduct
        // `Ntt35ConvolutionLauncher.Square(Workspace, _tempBase, _product, _productScratch)`
        // -> `GpuBigIntMath.Mul(_tempBase, _tempBase, _product)`
        var multiplyStep = CaptureStep(workspace, buffers.Multiply);
        var squareStep = CaptureStep(workspace, buffers.Square);

        output.WriteLine(
            $"{modulusBits} bits: rented multiply {rentedMultiply}, rented square {rentedSquare}, " +
            $"multiply step {multiplyStep}, square step {squareStep}");
        Assert.Equal(0, multiplyStep.Leases);
        Assert.Equal(0, multiplyStep.Releases);
        Assert.Equal(0, squareStep.Leases);
        Assert.Equal(0, squareStep.Releases);
        if (squareNodes != 0)
        {
            Assert.Equal((long)squareNodes, squareStep.Nodes);
            Assert.Equal((long)multiplyNodes, multiplyStep.Nodes);
        }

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

        // The plain ladder in the order of WalkLadder (low bit first, a multiply for a set bit, then a square), with
        // every temporary buffer the ladder owns filled with 0xFFFFFFFF after each step. Unlike WalkLadder, the loop
        // also squares after the top bit and once more; those squares change only the base, not the result. Every
        // buffer of the three NTT scratches is poisoned: the operand transforms (A and B per prime), the
        // transposition targets (one per prime) and the block carries; so are the product a, h·r, q·M and the
        // remainder. None is left out; each is written in full or its stale words are read as zero padding, which is
        // what a dirty buffer would break. The result and the base (the state) and M and r (the constants) are not
        // poisoned. The modulus has no leading zero bits, so the final reduction does nothing and TempResult after
        // the steps is the power itself; with leading zero bits it is the power modulo M.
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

        // Every bit set: the multiply graph and the square graph run alternately for the whole ladder. The modulus has
        // no leading zero bits, so TempResult after the replays is the power itself (no final reduction is needed).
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
        var cases =
            from words in new[] { 40, 70 }
            from leadingZeroBits in new[] { 0, 31 }
            from kind in Enum.GetValues<ModulusKind>()
            from exponent in new[] { 0u, 1u, 0xB5u }
            select (words, leadingZeroBits, kind, exponent);
        var data = new TheoryData<int, int, ModulusKind, uint>();
        foreach (var (words, leadingZeroBits, kind, exponent) in cases)
        {
            data.Add(words, leadingZeroBits, kind, exponent);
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
    public void PrepareLadder_Disposed_ReleasesEveryBufferWithTheLadder()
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
            scratchBuffers = CountBuffers(buffers.ProductScratch) + CountBuffers(buffers.HighProductScratch) +
                             CountBuffers(buffers.QuotientProductScratch);
            duringLife = workspace.GetMemoryStatistics().LiveBuffers;
        }

        var after = workspace.GetMemoryStatistics();

        // The ladder holds M, r, its result, base, product a, h·r, q·M and remainder (8 buffers), and the buffers of
        // its three NTT scratches; all of them are released with it.
        // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `_quotientProductScratch = quotientProductScratch;`
        // -> `_quotientProductScratch = productScratch;` (removing a Dispose call instead is stopped by GSH0022)
        Assert.Equal(before.LiveBuffers + 8 + scratchBuffers, duringLife);
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        Assert.Equal(before.LiveWords, after.LiveWords);
        workspace.ThrowIfDeviceErrors();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Ladder_ScratchAllocationFails_ReleasesTheBuffersMadeBefore()
    {
        CudaCapability.EnsureGpuAvailable();

        // For n = 2^23 + 1 the product x·y has 2n = 2^24 + 2 words, 2 words above the 2^24-word NTT product limit, so
        // the first scratch throws (before it takes any buffer), after the six buffers of the ladder were made. With
        // n = 2^23 the scratch of h·r (2n + 2 words) would throw instead, but only after the scratch of x·y at the
        // limit, whose buffers take gigabytes. The memory manager has no fault injection, so this real limit is the
        // failure; the constants and the base stay with the caller.
        const int NumWords = (1 << 23) + 1;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
        using var constants = new NWordBarrettConstants(
            new GpuBigUInt(workspace, NumWords), new GpuBigUInt(workspace, NumWords + 1), leadingZeroBits: 0);
        using var baseValue = new GpuBigUInt(workspace, NumWords);
        var before = workspace.GetMemoryStatistics();

        // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `remainder.Dispose();` -> removed (the catch block)
        Assert.Throws<ArgumentException>(() => new NWordBarrettLadder(constants, baseValue));

        var after = workspace.GetMemoryStatistics();
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        Assert.Equal(before.LiveWords, after.LiveWords);
        workspace.ThrowIfDeviceErrors();
    }

    // A base narrower than the modulus makes the ladder throw after the constants were computed: PrepareLadder frees
    // them again.
    // mutant: ModPowZeroSyncController.cs:PrepareLadder `constants.Dispose();` -> removed
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void PrepareLadder_LadderConstructorThrows_ReleasesTheConstants()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
        using var modulus = GpuBigUInt.FromBigInteger(workspace, (BigInteger.One << 127) + 1, 4);
        using var baseValue = new GpuBigUInt(workspace, 3);
        var before = workspace.GetMemoryStatistics();

        Assert.Throws<ArgumentException>(() => ModPowZeroSyncController.PrepareLadder(baseValue, modulus));

        var after = workspace.GetMemoryStatistics();
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        Assert.Equal(before.LiveWords, after.LiveWords);
        workspace.ThrowIfDeviceErrors();
    }

    private static int CountBuffers(Ntt35ConvolutionLauncher.NttMultiplyScratch scratch) =>
        scratch.OperandA.Length + scratch.OperandB.Length + scratch.TmpBufs.Length + 1;

    // A random value of exactly the given bit length (the top bit set), for bit counts that are not whole bytes.
    private static BigInteger RandomWithBitLength(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        var value = new BigInteger(bytes) & ((BigInteger.One << bits) - 1);
        return value | (BigInteger.One << (bits - 1));
    }

    private static void Poison(GpuWorkspace workspace, NWordBarrettLadder buffers)
    {
        Fill(workspace, buffers.Product);
        Fill(workspace, buffers.HighProduct);
        Fill(workspace, buffers.QuotientProduct);
        Fill(workspace, buffers.Remainder);
        Poison(workspace, buffers.ProductScratch);
        Poison(workspace, buffers.HighProductScratch);
        Poison(workspace, buffers.QuotientProductScratch);
    }

    private static void Poison(GpuWorkspace workspace, Ntt35ConvolutionLauncher.NttMultiplyScratch scratch)
    {
        foreach (var buffer in scratch.OperandA
                     .Concat(scratch.OperandB)
                     .Concat(scratch.TmpBufs)
                     .Append(scratch.BlockCarries))
        {
            Fill(workspace, buffer);
        }
    }

    private static void Fill(GpuWorkspace workspace, GpuBigUInt buffer)
    {
        if (buffer.NumWords == 0)
        {
            return;
        }

        var words = new uint[buffer.NumWords];
        Array.Fill(words, PoisonWord);
        workspace.Provider.CopyHostToDevice(buffer.DevicePointer, words, words.Length, workspace.Stream);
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
