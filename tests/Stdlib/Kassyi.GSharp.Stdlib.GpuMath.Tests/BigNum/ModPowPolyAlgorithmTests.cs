using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

[TestTarget(ExecutionTarget.GpuExecution)]
public class ModPowPolyAlgorithmTests : IDisposable
{
    private readonly GpuTestWorkspace _testWorkspace;

    public ModPowPolyAlgorithmTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(4096, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Context => _testWorkspace.Workspace;

    public void Dispose() => _testWorkspace.Dispose();

    private static BigInteger GenerateRandomBigInteger(int bits, Random rng)
    {
        var bytes = new byte[(bits + 7) / 8];
        rng.NextBytes(bytes);

        var positiveBytes = new byte[bytes.Length + 1];
        Array.Copy(bytes, positiveBytes, bytes.Length);

        int excessBits = (bytes.Length * 8) - bits;
        if (excessBits > 0)
        {
            positiveBytes[bytes.Length - 1] &= (byte)(0xFF >> excessBits);
        }

        return new BigInteger(positiveBytes);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(1024)] // Boundary of PolyAlgorithmThreshold (uses ModPowNttHostController MegaKernel)
    [InlineData(2048)] // Crosses over to ModPowZeroSyncController
    [InlineData(4096)] // Crosses over to ModPowZeroSyncController
    public void ModPow_PolyAlgorithmCrossOver_MatchesBigIntegerReference(int bitLength)
    {
        CudaCapability.EnsureGpuAvailable();

        // Arrange: Generate random BigIntegers.
        // For >1024-bit host-loop crossover cases, use a 64-bit (2-word) exponent to verify full-width
        // 2048/4096-bit multiplications and Barrett reductions across word boundaries without thousands of host-loop iterations.
        int expBitLength = bitLength <= Context.PolyAlgorithmThreshold ? bitLength / 2 : 64;
        var rng = new Random(1337 + bitLength);
        var baseValue = GenerateRandomBigInteger(bitLength, rng);
        var expValue = GenerateRandomBigInteger(expBitLength, rng);
        var modValue = GenerateRandomBigInteger(bitLength, rng);

        // Ensure mod is odd for Montgomery reduction (as a general strictness check, though ModPow should handle it)
        if (modValue.IsEven)
        {
            modValue += 1;
        }

        var expected = BigInteger.ModPow(baseValue, expValue, modValue);

        var numWords = (bitLength + 31) / 32;

        using var gpuBase = GpuBigUInt.FromBigInteger(Context, baseValue, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(Context, expValue, numWords);
        using var gpuMod = GpuBigUInt.FromBigInteger(Context, modValue, numWords);
        using var gpuResult = new GpuBigUInt(Context, numWords);

        // Act
        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

        // Assert
        var actual = gpuResult.ToBigInteger();
        Assert.Equal(expected, actual);
    }

    // ModPowNttHostController launches ModPowNttMegaKernel with one block sized by ChooseBlockDim (256 up to 512
    // points, 512 at 1024 points, and the largest block that fits above, 768 on sm_86). The kernel resolves the
    // carries of each product in chunks of one block (BlockDimension.X), writing one block carry per chunk into
    // BlockCarries. Its largest product (the Barrett step) has 2n + (3n + 16) = 5n + 16 words: n = 99 gives 511 words
    // (1 chunk of 512), n = 100 gives 516 words (1 chunk of 768), n = 200 gives 1016 words (2 chunks of 768, more than
    // a 1024-word chunk allocation holds), and n = 3270 gives 16366 words (22 chunks of 768).
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/
    //   NttWorkspaceBuffers.cs:NttWorkspaceBuffers `ChunkSize = carryChunkSize;` -> `ChunkSize = 1024;`
    //   input: numWords 200 and 3270 (ThrowIfBlockCarriesTooSmall throws before the launch)
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntDivRemKernels.NttProduct.cu.cs:ExecuteNttResiduesToWords16
    //   `int numBlocks = (numWordsResult + chunkSize - 1) / chunkSize;` -> `int numBlocks = 1;`
    //   input: numWords 3270 (the carries across chunks 1..20 are lost and the result differs from BigInteger.ModPow)
    // numWords 99 transforms 1024 points as one shared-memory row on 512 threads (one butterfly per thread); numWords
    // 100 and 200 transform 2048 points as 32 x 64 (768 threads batch 24 rows of 32 points and 12 rows of 64); numWords
    // 3270 transforms 2^15 = 128 x 256 points (N1 != N2, column read).
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.cu.cs:ConfigureColumnPassArgs
    //   `args.ColumnStride = args.Grid.N2;` -> `args.Grid.N1`
    //   input: numWords 3270
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.SharedRow.cu.cs:ExecuteNttSharedRowBatch
    //   `firstRow + slot * GridDimension.X, id & (halfLength - 1), modulus` -> `firstRow + slot`
    //   input: numWords 3270
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(99)]
    [InlineData(100)]
    [InlineData(200)]
    [InlineData(3270)]
    public void ModPow_NttPathCarryChunksOfLaunchBlock_MatchesBigIntegerReference(int numWords)
    {
        CudaCapability.EnsureGpuAvailable();
        AssertModPowNttMatchesBigIntegerReference(numWords);
    }

    // ModPowNttHostController launches one block (smCount: 1), so ChooseBlockDim selects 256 threads for 48 words
    // (M = 512 <= 2 * 1 * 256), 512 for 99 words (M = 1024 <= 2 * 1 * 512), and the largest block that fits for 100
    // words (M = 2048; 768 on sm_86 with 78 registers per thread).
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/ModPowNttHostController.cs:Execute
    //   `gridDim: 1, blockDim: shape.BlockDim` -> `blockDim: 256`
    //   input: numWords 99 and 100
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/ModPowNttHostController.cs:Execute
    //   `smCount: 1` -> `smCount: null`
    //   input: numWords 99 and 100 on a multi-SM GPU
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:PrepareLaunchShape
    //   `var blockDim = ChooseBlockDim(transformLength, effectiveSmCount, largestFitting, candidates);`
    //   -> `largestFitting`
    //   input: numWords 48 and 99
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(48, 256)]
    [InlineData(99, 512)]
    [InlineData(100, 0)]
    public void ModPow_NttPath_ChoosesBlockSizeOfTheRule(int numWords, int expectedBlockSize)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        workspace.PolyAlgorithmThreshold = numWords * 32;

        var seed = 606 + numWords;
        var random = new Random(seed);
        var modValue = GenerateFullWidthBigInteger(random, numWords * 32) | BigInteger.One;
        var baseValue = GenerateFullWidthBigInteger(random, numWords * 32) % modValue;
        var expValue = GenerateFullWidthBigInteger(random, 64);

        var expected = BigInteger.ModPow(baseValue, expValue, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, 2);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
        using var gpuResult = new GpuBigUInt(workspace, numWords);

        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

        Assert.True(expected == gpuResult.ToBigInteger(), $"seed {seed} mismatch");
        var sharedMemBytes = CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(
            CooperativeMegaKernelLauncher.TransformLengthFor16(5 * numWords + 16));
        var expectedBlockDim = expectedBlockSize != 0
            ? (uint)expectedBlockSize
            : CooperativeMegaKernelLauncher.ResolveCooperativeBlockDim(
                workspace,
                static () => GpuBigIntDivRemKernels.ResolveModPowNttMegaKernel(),
                CooperativeMegaKernelLauncher.ModPowKernelName,
                sharedMemBytes);
        Assert.Equal(expectedBlockDim, workspace.LastModPowNttBlockDim);
    }

    // A 9-word exponent (288 bits) spans two ModPowNttMegaKernel launches (chunkWords = 8: [0, 8) and [8, 9)).
    // The second launch continues the state initialized at StartWord == 0 (TempResult, TempBase, Kept2, Kept3).
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel
    //   `if (expSlice.StartWord == 0)` -> `if (expSlice.StartWord == 0 && expSlice.EndWord == topWord + 1)`
    //   input: numWords 48, 9-word exponent (288 bits)
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_NttPathMultiChunkExponent_MatchesBigIntegerReference()
    {
        CudaCapability.EnsureGpuAvailable();
        const int NumWords = 48;
        const int ExponentWords = 9;
        using var workspace = new GpuWorkspace(Math.Max(4096, NumWords * 16), GpuExecutionEngine.GSharpAot);
        workspace.PolyAlgorithmThreshold = NumWords * 32;

        var seed = 2132;
        var random = new Random(seed);
        var modValue = GenerateFullWidthBigInteger(random, NumWords * 32) | BigInteger.One;
        var baseValue = GenerateFullWidthBigInteger(random, NumWords * 32) % modValue;
        var expValue = GenerateFullWidthBigInteger(random, ExponentWords * 32);

        var expected = BigInteger.ModPow(baseValue, expValue, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, NumWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, ExponentWords);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, NumWords);
        using var gpuResult = new GpuBigUInt(workspace, NumWords);

        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

        var actual = gpuResult.ToBigInteger();
        // Multi-chunk launches must preserve kept NTT transforms (Kept2/Kept3) across chunks and match
        // BigInteger.ModPow.
        Assert.True(expected == actual, $"seed {seed}: expected {expected}, actual {actual}");
    }

    // The NTT mega kernel walks the exponent only up to its top set bit: the zero words above it are not visited and
    // the squaring after the top bit is skipped. The exponents below are written as hex (the buffer width in words is
    // the second argument): 0 (empty walk, the result is 1), 1 (the top bit is bit 0, no squaring), 3, 2^31 + 1 (top
    // bit 31 of word 0), the same small exponents in 4, 9 and 16 word buffers (zero words above), 2^255 + 1 (top bit 31
    // of word 7, the last word of the first launch), 2^256 + 3 (top word 8, second launch of one word), 2^287 + 5 (top
    // bit 31 of word 8) and dense random exponents of 160, 288 and 512 bits with their top bit set. Each row runs with
    // moduli of 16 and 48 words, both on the NTT path (PolyAlgorithmThreshold is set to the modulus width).
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel
    //   `if (isTopWord && bit > topBit)` -> `if (isTopWord && bit >= topBit)` (the top set bit is not walked)
    //   input: every row with a non-zero exponent
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel
    //   `bool isTopWord = i == topWord;` -> `bool isTopWord = i == topWord - 1;` (the walk stops one word early)
    //   input: every row with a non-zero exponent
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel
    //   `!(isTopWord && bit == topBit)` -> `!(bit == topBit)` (a word below the top word skips a squaring)
    //   input: every row whose top bit is above bit 0 and whose top word is above word 0
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/ModPowExponentPlan.cs:EffectiveWords
    //   `TopWord + 1` -> `TopWord` (the last word is not walked) or `TopWord + 2` (launches past the plan)
    //   input: every row with a non-zero exponent
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel
    //   `if (expSlice.EndWord == topWord + 1)` -> `if (expSlice.EndWord == expSlice.Words.Length)`
    //   input: every row whose buffer is wider than its top word + 1 (the result is never copied out)
    // mutant: ModPowExponentPlan.cs:LaunchCount
    //   `Math.Max(1, (int)(((long)EffectiveWords + ChunkWords - 1) / ChunkWords))` ->
    //   `(int)(((long)EffectiveWords + ChunkWords - 1) / ChunkWords)` (the exponent 0 plans no launch: the result
    //   buffer is not written)
    //   input: exponent 0
    // The squaring that the top set bit leaves out does not change the result: the test of the kept square below
    // (ModPow_NttPathExponent_WalksToTheTopBitAndNoFurther) covers it.
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("0", 1)]
    [InlineData("0", 16)]
    [InlineData("1", 1)]
    [InlineData("3", 1)]
    [InlineData("80000001", 1)]
    [InlineData("3", 4)]
    [InlineData("3", 9)]
    [InlineData("3", 16)]
    [InlineData("80000001", 16)]
    [InlineData("8000000000000000000000000000000000000000000000000000000000000001", 16)]
    [InlineData("10000000000000000000000000000000000000000000000000000000000000003", 9)]
    [InlineData("10000000000000000000000000000000000000000000000000000000000000003", 16)]
    [InlineData("800000000000000000000000000000000000000000000000000000000000000000000005", 9)]
    [InlineData("a6db27bec43cc49ff656533cd71c77a0e050a601", 16)]
    [InlineData("a8795b57b535c2bbfcc72db00287362717a4d1c9752d36b89044e6579fb67694364d1d83", 9)]
    [InlineData(
        "8bdfa35ea9084f9be1e26206c79924c66cb5ababe1a1f0099e3d4c1b21bb2d51"
        + "e1569598cb9394bc90ccc83d7b00ca0c4abc3a3f4211bffaba62c54fb82d06b1",
        16)]
    public void ModPow_NttPathExponentShape_MatchesBigIntegerReference(string exponentHex, int exponentWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var expValue = BigInteger.Parse("0" + exponentHex, System.Globalization.NumberStyles.AllowHexSpecifier);

        foreach (var numWords in new[] { 16, 48 })
        {
            using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
            workspace.PolyAlgorithmThreshold = numWords * 32;

            var random = new Random(2673 + numWords);
            var modValue = GenerateFullWidthBigInteger(random, numWords * 32) | BigInteger.One;
            var baseValue = GenerateFullWidthBigInteger(random, numWords * 32) % modValue;
            var expected = BigInteger.ModPow(baseValue, expValue, modValue);

            using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
            using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, exponentWords);
            using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
            using var gpuResult = new GpuBigUInt(workspace, numWords);

            GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

            // The mega kernel ran (the zero-sync loop does not record a block size).
            Assert.NotEqual(0u, workspace.LastModPowNttBlockDim);
            var actual = gpuResult.ToBigInteger();
            Assert.True(
                expected == actual,
                $"numWords {numWords}, exponent 0x{exponentHex} in {exponentWords} words: "
                + $"expected {expected}, actual {actual}");
        }
    }

    // How far the mega kernel walks: after the call, the square of the base that it keeps (XSquared) is
    // base^(2^(L - 1)) for an exponent of bit length L >= 1 (the squaring after the top set bit is skipped, and no bit
    // above it is walked), and the base itself for the exponent 0. A walk that runs past the top bit, or squares after
    // it, leaves a higher power: 2^(32 * (TopWord + 1) - 1) at the end of the top word, or base^(2^L). The exponents:
    // top bit 0, 1 and 31 of word 0, the same in wider buffers, top bit 0 of word 8 (the second launch), top bit 4 of
    // word 3 and top bit 31 of word 4, and a dense exponent of 512 bits. The exponent 0 is in a 1 and a 16 word buffer.
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel `if (isTopWord && bit > topBit)` ->
    //         `if (isTopWord && bit > 31)` (the top word is walked to its end)
    //   input: every row whose top bit is below 31
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel `!(isTopWord && bit == topBit)` -> `true`
    //         (the top set bit squares the base too)
    //   input: every row with a non-zero exponent
    // mutant: GpuBigIntDivRemKernels.ModPow.cu.cs:ModPowNttMegaKernel `if (isTopWord && bit > topBit)` ->
    //         `if (isTopWord && bit >= topBit)` (the top set bit is not walked)
    //   input: every row with a non-zero exponent
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("0", 1)]
    [InlineData("0", 16)]
    [InlineData("1", 1)]
    [InlineData("2", 1)]
    [InlineData("3", 1)]
    [InlineData("5", 4)]
    [InlineData("80000001", 1)]
    [InlineData("10000000000000000000000000000003", 4)]
    [InlineData("10000000000000000000000000000000000000000000000000000000000000003", 9)]
    [InlineData("a6db27bec43cc49ff656533cd71c77a0e050a601", 16)]
    [InlineData(
        "8bdfa35ea9084f9be1e26206c79924c66cb5ababe1a1f0099e3d4c1b21bb2d51"
        + "e1569598cb9394bc90ccc83d7b00ca0c4abc3a3f4211bffaba62c54fb82d06b1",
        16)]
    public void ModPow_NttPathExponent_WalksToTheTopBitAndNoFurther(string exponentHex, int exponentWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var expValue = BigInteger.Parse("0" + exponentHex, System.Globalization.NumberStyles.AllowHexSpecifier);
        var bitLength = expValue.IsZero ? 0 : (int)expValue.GetBitLength();

        foreach (var numWords in new[] { 16, 48 })
        {
            using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
            var random = new Random(2673 + numWords);
            var modValue = GenerateFullWidthBigInteger(random, numWords * 32) | BigInteger.One;
            var baseValue = GenerateFullWidthBigInteger(random, numWords * 32) % modValue;

            using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
            using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, exponentWords);
            using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
            using var gpuResult = new GpuBigUInt(workspace, numWords);

            var keptSquare = BigInteger.MinusOne;
            ModPowNttHostController.Execute(
                gpuBase, gpuExp, gpuMod, gpuResult,
                scratch => keptSquare = scratch.XSquared.ToBigInteger());

            var expectedSquare = bitLength == 0
                ? baseValue
                : BigInteger.ModPow(baseValue, BigInteger.One << (bitLength - 1), modValue);
            Assert.True(
                expectedSquare == keptSquare % modValue,
                $"numWords {numWords}, exponent 0x{exponentHex} in {exponentWords} words: the kept square is not "
                + $"base^(2^{Math.Max(bitLength - 1, 0)}) (expected {expectedSquare}, actual {keptSquare % modValue})");
            Assert.Equal(BigInteger.ModPow(baseValue, expValue, modValue), gpuResult.ToBigInteger());
        }
    }

    // An exponent given as a view of no words is the exponent 0: the result is 1 and the plan has no word to walk, so
    // the kernel reads none of it. The kernel cannot show a read of word 0: a CUDA int index is not range checked in
    // any build, and the walk would stop at once (bit 0 is above the top bit -1) with the same values. The test asserts
    // the plan on the host instead.
    // mutant: ModPowExponentPlan.cs:FromBitLength `return new ModPowExponentPlan(topWord: -1, topBit: -1);` ->
    //         `return new ModPowExponentPlan(topWord: 0, topBit: -1);` (the one launch walks word 0 of the exponent)
    // mutant: ModPowExponentPlan.cs:Create `return new ModPowExponentPlan(topWord: -1, topBit: -1);` ->
    //         `return new ModPowExponentPlan(topWord: 0, topBit: -1);`
    //   input: this test (the plan assertions)
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_NttPathExponentOfNoWords_IsTheExponentZero()
    {
        CudaCapability.EnsureGpuAvailable();
        const int NumWords = 16;
        using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.GSharpAot);
        var random = new Random(2673);
        var modValue = GenerateFullWidthBigInteger(random, NumWords * 32) | BigInteger.One;
        var baseValue = GenerateFullWidthBigInteger(random, NumWords * 32) % modValue;

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, NumWords);
        using var gpuWords = GpuBigUInt.FromBigInteger(workspace, BigInteger.One, 1);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, NumWords);
        using var gpuResult = GpuBigUInt.FromBigInteger(workspace, modValue - 1, NumWords);
        using var gpuNoWords = gpuWords.BorrowWords(1, 0);

        var keptSquare = BigInteger.MinusOne;
        ModPowNttHostController.Execute(
            gpuBase, gpuNoWords, gpuMod, gpuResult,
            scratch => keptSquare = scratch.XSquared.ToBigInteger());

        Assert.Equal(BigInteger.One, gpuResult.ToBigInteger());
        Assert.Equal(baseValue, keptSquare % modValue);

        // The plan of the exponent 0 has no word, from the bit length (the host controller) and from the words.
        var fromBitLength = ModPowExponentPlan.FromBitLength(0);
        Assert.Equal((-1, -1, 0, 1), (fromBitLength.TopWord, fromBitLength.TopBit, fromBitLength.EffectiveWords,
            fromBitLength.LaunchCount));
        var fromWords = ModPowExponentPlan.Create([]);
        Assert.Equal((-1, -1, 0, 1), (fromWords.TopWord, fromWords.TopBit, fromWords.EffectiveWords,
            fromWords.LaunchCount));
    }

    // 6600 words transforms 2^17 = 256 x 512 points (N1 != N2) on one block of the largest fitting block size (768
    // threads on sm_86) through the transposes.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.cu.cs:ExecuteForwardNtt / :ExecuteInverseNtt
    //   `TransposeTiles(buffer, temporaryBuffer, length2, length1, matrixCount);` -> `(..., length1, length2, matrixCount)`
    //   input: numWords 6600
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_NttPathThroughTransposes_MatchesBigIntegerReference()
    {
        CudaCapability.EnsureGpuAvailable();
        AssertModPowNttMatchesBigIntegerReference(6600);
    }

    // A modulus of all one bits (2^(32n) - 1, odd), the base one below it (2^(32n) - 2) and an exponent of all one bits
    // (2^64 - 1, so that the multiply branch is taken at every one of the 64 steps): every word of the products and of
    // the Barrett reciprocal is at its largest, so the coefficients of the NTT products and the carry chains are as
    // long as they get, and the unpacked 16-bit digits are all 0xFFFF. The modular exponentiation keeps two primes of
    // 16-bit digits, and its transform lengths are the ones it had before the inverse square root and the reciprocal
    // took three primes (numWords 99: 1024 points as one row, 202: 4096 points as 64 x 64, 400: 8192 points as
    // 64 x 128); the reciprocal inside runs on the three-prime transform. The oracle is BigInteger.ModPow.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.cu.cs:ExecuteNttCrt2Residues
    //   `ulong value2 = ModMul2(residues[transformLength + index], inverseLength2);`
    //   -> `ulong value2 = ModMul2(residues[index], inverseLength2);`
    //   input: numWords 99, 202 and 400
    // input: numWords 99, 202, 400
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(99)]
    [InlineData(202)]
    [InlineData(400)]
    public void ModPow_AllOnesNearModulus_MatchesBigIntegerReference(int numWords)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        workspace.PolyAlgorithmThreshold = numWords * 32;

        var modValue = (BigInteger.One << (numWords * 32)) - 1;
        var baseValue = modValue - 1;
        var expValue = (BigInteger.One << 64) - 1;
        var expected = BigInteger.ModPow(baseValue, expValue, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, 2);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
        using var gpuResult = new GpuBigUInt(workspace, numWords);

        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

        var actual = gpuResult.ToBigInteger();
        Assert.True(expected == actual, $"numWords {numWords}: expected {expected}, actual {actual}");
    }

    private static void AssertModPowNttMatchesBigIntegerReference(int numWords)
    {
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        // Send numWords-word operands to the NTT MegaKernel (ModPowNttHostController) instead of the zero-sync loop.
        workspace.PolyAlgorithmThreshold = numWords * 32;

        var seed = 606 + numWords;
        var random = new Random(seed);
        // The top bit of the modulus is set so that every one of its numWords words is significant.
        var modValue = GenerateFullWidthBigInteger(random, numWords * 32) | BigInteger.One;
        var baseValue = GenerateFullWidthBigInteger(random, numWords * 32) % modValue;
        // A 2-word exponent keeps the run at 64 square-and-multiply steps, each with full-width NTT products.
        var expValue = GenerateFullWidthBigInteger(random, 64);

        var expected = BigInteger.ModPow(baseValue, expValue, modValue);

        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(workspace, expValue, 2);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
        using var gpuResult = new GpuBigUInt(workspace, numWords);

        GpuBigIntDivRem.ModPow(gpuBase, gpuExp, gpuMod, gpuResult);

        var actual = gpuResult.ToBigInteger();
        // The result equals the reference modular power computed from the host-side inputs.
        Assert.True(expected == actual, $"seed {seed}: expected {expected}, actual {actual}");
    }

    private static BigInteger GenerateFullWidthBigInteger(Random random, int bits)
    {
        var bytes = new byte[bits / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0; // sign byte: keep the value non-negative
        bytes[^2] |= 0x80; // top bit of the value
        return new BigInteger(bytes);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_ZeroOneAndExtrema_MatchesBigIntegerOrThrowsExpectedExceptions()
    {
        CudaCapability.EnsureGpuAvailable();
        
        // Arrange
        var modValue = BigInteger.Parse("123456789012345678901234567890123456789012345678901234567891"); // odd
        var numWords = 10;
        
        using var gpuMod = GpuBigUInt.FromBigInteger(Context, modValue, numWords);
        using var gpuResult = new GpuBigUInt(Context, numWords);

        // 1. Base 0
        using var gpuBase0 = GpuBigUInt.FromBigInteger(Context, BigInteger.Zero, numWords);
        using var gpuExp = GpuBigUInt.FromBigInteger(Context, new BigInteger(5), numWords);
        GpuBigIntDivRem.ModPow(gpuBase0, gpuExp, gpuMod, gpuResult);
        Assert.Equal(BigInteger.ModPow(BigInteger.Zero, 5, modValue), gpuResult.ToBigInteger());

        // 2. Exponent 0
        using var gpuBase5 = GpuBigUInt.FromBigInteger(Context, new BigInteger(5), numWords);
        using var gpuExp0 = GpuBigUInt.FromBigInteger(Context, BigInteger.Zero, numWords);
        GpuBigIntDivRem.ModPow(gpuBase5, gpuExp0, gpuMod, gpuResult);
        Assert.Equal(BigInteger.ModPow(5, BigInteger.Zero, modValue), gpuResult.ToBigInteger());
        
        // 3. Base 1
        using var gpuBase1 = GpuBigUInt.FromBigInteger(Context, BigInteger.One, numWords);
        GpuBigIntDivRem.ModPow(gpuBase1, gpuExp, gpuMod, gpuResult);
        Assert.Equal(BigInteger.ModPow(BigInteger.One, 5, modValue), gpuResult.ToBigInteger());

        // 4. Modulus 0 (DivideByZeroException)
        using var gpuMod0 = GpuBigUInt.FromBigInteger(Context, BigInteger.Zero, numWords);
        Assert.Throws<DivideByZeroException>(() => GpuBigIntDivRem.ModPow(gpuBase5, gpuExp, gpuMod0, gpuResult));

        // 5. Size Mismatch (ArgumentException)
        using var gpuMismatch = new GpuBigUInt(Context, numWords + 1);
        Assert.Throws<ArgumentException>(() => GpuBigIntDivRem.ModPow(gpuMismatch, gpuExp, gpuMod, gpuResult));
    }

    // ExecuteModPowNttMegaKernel must reject invalid blockDim before NttWorkspaceBuffers allocation or kernel launch;
    // otherwise n = 64 with blockDim = 260 returns a wrong result without throwing.
    // mutant: KernelAdvancedMathHandler.cs:ThrowIfModPowShapeInvalid `ThrowIfInvalidMegaKernelBlockDim(blockDim);` ->
    //         removed
    // input: n = 64, targetBits = 96 * 64 + 512, exp = 65537, blockDim = 260
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(260u)]
    [InlineData(0u)]
    [InlineData(31u)]
    [InlineData(33u)]
    [InlineData(1025u)]
    [InlineData(1056u)]
    public void ExecuteModPowNttMegaKernel_InvalidBlockDim_ThrowsArgumentOutOfRangeException(uint blockDim)
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = 64;
        const int TargetBits = 96 * NumWords + 512;
        var (gpuBase, gpuExp, gpuMod, gpuRecip, gpuResult, _) =
            CreateModPowNttMegaKernelTestInputs(Context, NumWords, TargetBits, new BigInteger(65537));
        using (gpuBase)
        using (gpuExp)
        using (gpuMod)
        using (gpuRecip)
        using (gpuResult)
        {
            var beforeStats = Context.GetMemoryStatistics();
            var handler = new KernelAdvancedMathHandler();
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
                handler.ExecuteModPowNttMegaKernel(
                    Context, gpuBase, gpuResult, gpuMod, gpuRecip, gpuExp,
                    NumWords, TargetBits, gridDim: 1, blockDim: blockDim));

            Assert.Equal("blockDim", exception.ParamName);
            // mutant: KernelAdvancedMathHandler.cs:ThrowIfModPowShapeInvalid
            //         `ThrowIfInvalidMegaKernelBlockDim(blockDim);` moved after the first RentTemp (260u then throws
            //         only after renting)
            var afterStats = Context.GetMemoryStatistics();
            Assert.Equal(beforeStats.PeakLiveBuffers, afterStats.PeakLiveBuffers);
            Assert.Equal(beforeStats.DriverAllocations, afterStats.DriverAllocations);
        }
    }

    // A block size that passes the warp rules can still be too large for the registers of the ModPow kernel (1024
    // threads on an sm_86 device): the cooperative launch then fails with CUDA error 720 after the buffers are rented.
    // The method must reject it with ArgumentOutOfRangeException before renting.
    // mutant: KernelAdvancedMathHandler.cs:ThrowIfModPowShapeInvalid `ThrowIfModPowBlockDimDoesNotFit(` call removed
    //         (CudaException)
    // input: n = 64, blockDim = 1024 (skipped on a device where one block of 1024 threads fits)
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    public void ExecuteModPowNttMegaKernel_BlockDimTooLargeForTheKernel_ThrowsBeforeRenting()
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = 64;
        const int TargetBits = 96 * NumWords + 512;
        const uint BlockDim = 1024u;
        var transformLength = CooperativeMegaKernelLauncher.TransformLengthFor16(2 * NumWords + (TargetBits + 31) / 32);
        var sharedMemBytes = CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(transformLength);
        int blocksPerSm;
        using (new GpuKernelLoader.CudaContextScope(Context.IsolatedContext.Handle))
        {
            CudaException.ThrowIfError(CudaDriverApi.cuOccupancyMaxActiveBlocksPerMultiprocessor(
                out blocksPerSm, GpuBigIntDivRemKernels.ResolveModPowNttMegaKernel(), (int)BlockDim, sharedMemBytes));
        }

        Skip.If(blocksPerSm > 0, "One block of 1024 threads of the ModPow kernel fits on this device.");

        var (gpuBase, gpuExp, gpuMod, gpuRecip, gpuResult, _) =
            CreateModPowNttMegaKernelTestInputs(Context, NumWords, TargetBits, new BigInteger(65537));
        using (gpuBase)
        using (gpuExp)
        using (gpuMod)
        using (gpuRecip)
        using (gpuResult)
        {
            var beforeStats = Context.GetMemoryStatistics();
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new KernelAdvancedMathHandler().ExecuteModPowNttMegaKernel(
                    Context, gpuBase, gpuResult, gpuMod, gpuRecip, gpuExp,
                    NumWords, TargetBits, gridDim: 1, blockDim: BlockDim));

            Assert.Equal("blockDim", exception.ParamName);
            var afterStats = Context.GetMemoryStatistics();
            Assert.Equal(beforeStats.PeakLiveBuffers, afterStats.PeakLiveBuffers);
            Assert.Equal(beforeStats.DriverAllocations, afterStats.DriverAllocations);
            Assert.Equal(0u, Context.LastModPowNttBlockDim);
        }
    }

    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(256u)]
    [InlineData(96u)]
    public void ExecuteModPowNttMegaKernel_ValidWarpMultipleBlockDim_MatchesBigIntegerReference(uint blockDim)
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = 64;
        const int TargetBits = 96 * NumWords + 512;
        var (gpuBase, gpuExp, gpuMod, gpuRecip, gpuResult, expected) =
            CreateModPowNttMegaKernelTestInputs(Context, NumWords, TargetBits, new BigInteger(65537));
        using (gpuBase)
        using (gpuExp)
        using (gpuMod)
        using (gpuRecip)
        using (gpuResult)
        {
            new KernelAdvancedMathHandler().ExecuteModPowNttMegaKernel(
                Context, gpuBase, gpuResult, gpuMod, gpuRecip, gpuExp,
                NumWords, TargetBits, gridDim: 1, blockDim: blockDim);

            Assert.Equal(expected, gpuResult.ToBigInteger());
            Assert.Equal(blockDim, Context.LastModPowNttBlockDim);
        }
    }

    // When m > 65536 (n = 6600 -> m = 131072), TransposeTileBatches requires blockDim >= 256; warp multiples below
    // 256 must throw ArgumentOutOfRangeException before any NttWorkspaceBuffers or twiddle allocation.
    // mutant: KernelAdvancedMathHandler.cs:ThrowIfModPowShapeInvalid
    //         `ThrowIfStridedColumnBlockDimTooSmall(blockDim, transformLength);` -> removed
    // input: n = 6600, targetBits = 96 * 6600 + 512, exp = 3, blockDim = 32, 96, 224
    [SkippableTheory]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(32u)]
    [InlineData(96u)]
    [InlineData(224u)]
    public void ExecuteModPowNttMegaKernel_AboveStridedColumnLimitWithSmallBlockDim_ThrowsArgumentOutOfRangeException(
        uint blockDim)
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = 6600;
        const int TargetBits = 96 * NumWords + 512;
        using var workspace = new GpuWorkspace(NumWords * 16, GpuExecutionEngine.GSharpAot);
        var (gpuBase, gpuExp, gpuMod, gpuRecip, gpuResult, _) =
            CreateModPowNttMegaKernelTestInputs(workspace, NumWords, TargetBits, new BigInteger(3));
        using (gpuBase)
        using (gpuExp)
        using (gpuMod)
        using (gpuRecip)
        using (gpuResult)
        {
            var beforeStats = workspace.GetMemoryStatistics();
            var handler = new KernelAdvancedMathHandler();
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
                handler.ExecuteModPowNttMegaKernel(
                    workspace, gpuBase, gpuResult, gpuMod, gpuRecip, gpuExp,
                    NumWords, TargetBits, gridDim: 1, blockDim: blockDim));

            Assert.Equal("blockDim", exception.ParamName);
            var afterStats = workspace.GetMemoryStatistics();
            Assert.Equal(beforeStats.PeakLiveBuffers, afterStats.PeakLiveBuffers);
            Assert.Equal(beforeStats.DriverAllocations, afterStats.DriverAllocations);
            Assert.Equal(0u, workspace.LastModPowNttBlockDim);
        }
    }

    // Boundary check at m = 131072 > 65536: blockDim = 256 meets TransposeTileBatches' 8-warp tile minimum and
    // matches BigInteger.ModPow.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/KernelAdvancedMathHandler.cs:ThrowIfStridedColumnBlockDimTooSmall
    //         `blockDim < StridedColumnMinBlockDim` -> `blockDim <= StridedColumnMinBlockDim` (256u throws)
    // input: n = 6600, targetBits = 96 * 6600 + 512, exp = 3, blockDim = 256
    [SkippableFact]
    [Category(TestCategory.Stdlib)]
    [Scenario(TestScenario.Boundary)]
    public void ExecuteModPowNttMegaKernel_AboveStridedColumnLimitWithMinBlockDim_MatchesBigIntegerReference()
    {
        CudaCapability.EnsureGpuAvailable();

        const int NumWords = 6600;
        const int TargetBits = 96 * NumWords + 512;
        using var workspace = new GpuWorkspace(NumWords * 16, GpuExecutionEngine.GSharpAot);
        var (gpuBase, gpuExp, gpuMod, gpuRecip, gpuResult, expected) =
            CreateModPowNttMegaKernelTestInputs(workspace, NumWords, TargetBits, new BigInteger(3));
        using (gpuBase)
        using (gpuExp)
        using (gpuMod)
        using (gpuRecip)
        using (gpuResult)
        {
            const uint BlockDim = 256u;
            new KernelAdvancedMathHandler().ExecuteModPowNttMegaKernel(
                workspace, gpuBase, gpuResult, gpuMod, gpuRecip, gpuExp,
                NumWords, TargetBits, gridDim: 1, blockDim: BlockDim);

            Assert.True(expected == gpuResult.ToBigInteger(), "n=6600 blockDim=256 ModPow mismatch");
            Assert.Equal(BlockDim, workspace.LastModPowNttBlockDim);
        }
    }

    private static (
        GpuBigUInt Base,
        GpuBigUInt Exp,
        GpuBigUInt Mod,
        GpuBigUInt Reciprocal,
        GpuBigUInt Result,
        BigInteger Expected)
        CreateModPowNttMegaKernelTestInputs(
            GpuWorkspace workspace, int numWords, int targetBits, BigInteger expValue)
    {
        var random = new Random(606 + numWords);
        var modValue = GenerateFullWidthBigInteger(random, numWords * 32) | BigInteger.One;
        var baseValue = GenerateFullWidthBigInteger(random, numWords * 32) % modValue;
        var expected = BigInteger.ModPow(baseValue, expValue, modValue);
        var reciprocalValue = (BigInteger.One << targetBits) / modValue;
        var targetWords = (targetBits + 31) / 32;

        return (
            GpuBigUInt.FromBigInteger(workspace, baseValue, numWords),
            GpuBigUInt.FromBigInteger(workspace, expValue, 1),
            GpuBigUInt.FromBigInteger(workspace, modValue, numWords),
            GpuBigUInt.FromBigInteger(workspace, reciprocalValue, targetWords),
            new GpuBigUInt(workspace, numWords),
            expected);
    }
}
