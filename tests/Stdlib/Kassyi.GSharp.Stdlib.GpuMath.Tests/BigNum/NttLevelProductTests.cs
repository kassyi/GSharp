using System.Runtime.InteropServices;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1), for the product of the three-prime NTT at a length shorter than
// the twiddle table it reads:
// - Over a table of Mt points, a product that runs at L = Mt / 2^k points (every twiddle index shifted left by k, the
//   inverse transform scaled by 1 / L, the prime of a column chosen from L) equals the BigInteger product. The level
//   covers a single shared-memory row (L <= 1024, in both layouts of the rows: packed and by column), the strided
//   six-step (2048 <= L <= 65536) and the transposing six-step (L = 2^17), with k = 0 and k >= 1, and operands that
//   start at a word other than 0. No shorter level transposes, so the rows of L = 2^17 run only in the Stress
//   category (property-test-design §7), not shrunk.
// - The signatures that take no level are the full-length level: they give the product of the table length.
// - The level of a host call carries the shift log2(Mt / L) and 1 / L modulo each prime.
// Every expected value is computed here from the operand words the test holds.
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Stdlib)]
public class NttLevelProductTests
{
    private const int JunkWordsBeforeB = 3;

    // (table length, level length): 2048..65536 with k >= 1 (strided six-step), 1024 and 512 (one row), and a table of
    // another length with the same kinds of levels.
    public static TheoryData<int, int, uint> ProductCases() => CreateProductCases(
    [
        (1 << 17, 1 << 16), (1 << 17, 1 << 15), (1 << 17, 1 << 14), (1 << 17, 1 << 13),
        (1 << 17, 1 << 12), (1 << 17, 1 << 11), (1 << 17, 1 << 10), (1 << 17, 1 << 9),
        (1 << 12, 1 << 11), (1 << 12, 1 << 8)
    ]);

    // (table length, level length): L = 2^17 with k = 0 and k = 1, the only levels that transpose.
    public static TheoryData<int, int, uint> TransposingProductCases() => CreateProductCases(
    [
        (1 << 17, 1 << 17), (1 << 18, 1 << 17)
    ]);

    private static TheoryData<int, int, uint> CreateProductCases((int Table, int Level)[] levels)
    {
        uint[] blockSizes = [1024u, 512u, 256u];

        var data = new TheoryData<int, int, uint>();
        foreach (var (table, level) in levels)
        {
            foreach (var blockSize in blockSizes)
            {
                data.Add(table, level, blockSize);
            }
        }

        return data;
    }

    // A product at length L from a table of Mt points: the butterfly twiddles of every stage (the single-row path
    // reads only those), and above 1024 points the twiddles between the two passes of the six-step, come from the
    // table at every 2^k-th entry, the columns of the three primes Mt words apart in the table and L words apart in
    // the data.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.SharedRow.cu.cs:ExecuteNttButterflyStep
    //   `args.Twiddle[(residueBase + twiddleFactorIndex) << args.TwiddleShift]` -> `args.Twiddle[residueBase + twiddleFactorIndex]`
    // input: any row with L < Mt
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.SharedRow.cu.cs:ExecuteNttLoadAndTwiddleBefore
    //   `args.Twiddle[(twiddleIndex1 + (ulong)residueBase) << args.TwiddleShift]` -> `args.Twiddle[twiddleIndex1 + (ulong)residueBase]`
    // input: a row with L > 1024 and L < Mt (the single row applies no twiddle between passes)
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.SharedRow.cu.cs:ExecuteNttTwiddleAfterAndStore
    //   `args.Twiddle[(twiddleIndex1 + (ulong)residueBase) << args.TwiddleShift]` -> `args.Twiddle[twiddleIndex1 + (ulong)residueBase]`
    // input: a row with L > 1024 and L < Mt
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntDivRemKernels.NttProduct32.cu.cs:ExecuteNttResiduesToWords32
    //   `level.InverseLength1, level.InverseLength2,` -> `core.Ntt.InverseLength1, core.Ntt.InverseLength2,`
    // input: any row with L < Mt (the scale is off by 2^k)
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntDivRemKernels.NttProduct32.cu.cs:ExecuteNttUnpack32Residues
    //   `source[firstWord + i]` -> `source[i]`
    // input: operand B that starts after 3 other words
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntDivRemKernels.NttProduct.cu.cs:ExecuteNttPointwiseResidues
    //   `(1 << log2Length) < length` -> `(1 << log2Length) < core.Ntt.TransformLength`
    // input: any row with L < Mt (the columns of L words take the prime of the column of Mt words)
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ProductCases))]
    public void LevelProduct_ShorterThanTable_MatchesBigIntegerProduct(int tableLength, int level, uint blockSize) =>
        AssertLevelProduct(tableLength, level, blockSize);

    // The six-step that transposes the matrix into the scratch buffer and back, which only L = 2^17 reaches.
    [SkippableTheory]
    [Category(TestCategory.Stress)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(TransposingProductCases))]
    public void LevelProduct_TransposingLevel_MatchesBigIntegerProduct(int tableLength, int level, uint blockSize) =>
        AssertLevelProduct(tableLength, level, blockSize);

    private static void AssertLevelProduct(int tableLength, int level, uint blockSize)
    {
        CudaCapability.EnsureGpuAvailable();

        var levelLength = NttLevelLengths.Create(tableLength, level);
        foreach (var operands in CreateOperandCases(level, seed: 2133 + level))
        {
            var expected = FromWords(operands.A) * FromWords(operands.B);
            var numWordsResult = operands.A.Length + operands.B.Length;
            var bWithPrefix = PrefixWithJunk(operands.B);

            using var workspace = new GpuWorkspace(tableLength * 4, GpuExecutionEngine.GSharpAot);
            using var gpuA = new GpuBigUInt(workspace, operands.A);
            using var gpuB = new GpuBigUInt(workspace, bWithPrefix);
            using var gpuResult = new GpuBigUInt(workspace, numWordsResult);
            // The twiddle tables stay in the cache of the handler until their context is destroyed, and the workspace
            // runs in the shared context: the provider's handler keeps one table per length, where a new handler per
            // case would leave one behind each time.
            using var buffers = new NttWorkspaceBuffers(
                workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, tableLength, numWordsResult, (int)blockSize,
                GSharpKernelProvider.Instance.KernelAdvancedMath);
            Assert.Equal(tableLength, buffers.TransformLength);

            var core = BuildContext(gpuA, gpuResult, in buffers);
            var gridDim = CooperativeMegaKernelLauncher.ComputeClampedGridDim(
                buffers.ResidueCount, level, blockSize, workspace.DeviceSmCount);
            var sharedMemBytes = CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(tableLength);
            using (new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle))
            {
                NttLevelProductTestKernels.LaunchLevelProductKernelPtr(
                    core,
                    gpuA.ToProxy(),
                    gpuB.ToProxy(),
                    gpuResult.ToProxy(),
                    operands.A.Length,
                    JunkWordsBeforeB,
                    operands.B.Length,
                    numWordsResult,
                    levelLength.Length,
                    levelLength.TwiddleShift,
                    levelLength.InverseLength1,
                    levelLength.InverseLength2,
                    levelLength.InverseLength3,
                    gridDimX: gridDim,
                    blockDimX: blockSize,
                    sharedMemBytes: sharedMemBytes,
                    hStream: workspace.Stream);
            }

            // The product is exact: every word of it, not only its value, is the word of the BigInteger product.
            var actual = FromWords(gpuResult.ToHostArray());
            Assert.True(expected == actual,
                $"{operands.Name}: Mt = {tableLength}, L = {level}, B = {blockSize}, " +
                $"words {operands.A.Length} x {operands.B.Length}");
        }
    }

    // The signatures that take no level (the callers of the existing mega-kernels) run at the length of the table with
    // the shift 0 and the inverse lengths of the context.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Kernels/GpuBigIntNttKernels.cu.cs:CreateFullLengthLevel
    //   `TwiddleShift = 0,` -> `TwiddleShift = 1,`
    // input: Mt = 4096 (every product at the table length)
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1 << 9)]
    [InlineData(1 << 12)]
    public void FullLengthProduct_NoLevelGiven_MatchesBigIntegerProduct(int tableLength) =>
        AssertFullLengthProduct(tableLength);

    // The same at the table length that transposes.
    [SkippableFact]
    [Category(TestCategory.Stress)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void FullLengthProduct_TransposingTableLength_MatchesBigIntegerProduct() =>
        AssertFullLengthProduct(1 << 17);

    private static void AssertFullLengthProduct(int tableLength)
    {
        CudaCapability.EnsureGpuAvailable();

        const uint BlockSize = 512u;
        foreach (var operands in CreateOperandCases(tableLength, seed: 2134 + tableLength))
        {
            var expected = FromWords(operands.A) * FromWords(operands.B);
            var numWordsResult = operands.A.Length + operands.B.Length;

            using var workspace = new GpuWorkspace(tableLength * 4, GpuExecutionEngine.GSharpAot);
            using var gpuA = new GpuBigUInt(workspace, operands.A);
            using var gpuB = new GpuBigUInt(workspace, operands.B);
            using var gpuResult = new GpuBigUInt(workspace, numWordsResult);
            using var buffers = new NttWorkspaceBuffers(
                workspace, NttWorkspaceBuffers.MegaKernelResidueCount32, tableLength, numWordsResult, (int)BlockSize,
                GSharpKernelProvider.Instance.KernelAdvancedMath);

            var core = BuildContext(gpuA, gpuResult, in buffers);
            var gridDim = CooperativeMegaKernelLauncher.ComputeClampedGridDim(
                buffers.ResidueCount, tableLength, BlockSize, workspace.DeviceSmCount);
            var sharedMemBytes = CooperativeMegaKernelLauncher.ComputeMegaKernelSharedMemoryBytes(tableLength);
            using (new GpuKernelLoader.CudaContextScope(workspace.IsolatedContext.Handle))
            {
                NttLevelProductTestKernels.LaunchFullLengthProductKernelPtr(
                    core,
                    gpuA.ToProxy(),
                    gpuB.ToProxy(),
                    gpuResult.ToProxy(),
                    operands.A.Length,
                    operands.B.Length,
                    numWordsResult,
                    gridDimX: gridDim,
                    blockDimX: BlockSize,
                    sharedMemBytes: sharedMemBytes,
                    hStream: workspace.Stream);
            }

            var actual = FromWords(gpuResult.ToHostArray());
            Assert.True(expected == actual, $"{operands.Name}: Mt = {tableLength}");
        }
    }

    // A level shift is log2(Mt / L), and the scale is 1 / L modulo each prime: L times it is 1 modulo the prime.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/NttLevelLengths.cs:Create
    //   `InverseLength2 = primes[1].InverseOfLength(length),` -> `InverseLength2 = primes[1].InverseOfLength(tableLength),`
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/NttLevelLengths.cs:Create
    //   `BitOperations.Log2((uint)tableLength) - BitOperations.Log2((uint)length)` -> `BitOperations.Log2((uint)length)`
    // input: (4096, 512), (131072, 1024) and (2, 2)
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(4096, 512, 3)]
    [InlineData(131072, 1024, 7)]
    [InlineData(131072, 131072, 0)]
    [InlineData(2, 2, 0)]
    [InlineData(1 << 25, 2, 24)]
    public void Create_PowerOfTwoLengths_ShiftAndInverseLengthsOfTheLevel(int tableLength, int length, int shift)
    {
        var level = NttLevelLengths.Create(tableLength, length);

        Assert.Equal(length, level.Length);
        Assert.Equal(shift, level.TwiddleShift);
        uint[] primes = [NttPrimeArithmetic.Prime1, NttPrimeArithmetic.Prime2, NttPrimeArithmetic.Prime3];
        uint[] inverses = [level.InverseLength1, level.InverseLength2, level.InverseLength3];
        for (var column = 0; column < primes.Length; column++)
        {
            Assert.Equal(BigInteger.One, (BigInteger)length * inverses[column] % primes[column]);
        }
    }

    // A length that is not a power of two, below 2 or above the table has no twiddle at every 2^k-th entry.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/NttLevelLengths.cs:Create
    //   `length > tableLength` -> `length > 2 * tableLength`
    // input: (4096, 8192), (4096, 1), (4096, 0), (4096, 3000), (3000, 1024)
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(4096, 8192)]
    [InlineData(4096, 1)]
    [InlineData(4096, 0)]
    [InlineData(4096, -2)]
    [InlineData(4096, 3000)]
    [InlineData(3000, 1024)]
    public void Create_LengthOutOfRange_Throws(int tableLength, int length)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NttLevelLengths.Create(tableLength, length));
    }

    // The single-row transform packs the three columns into the shared rows when a block holds more than one row
    // (rowsPerBatch = max(1, B >> (log2 L - 1)) > 1 with one row per column), and runs the columns one after the other
    // otherwise. The cases of the product theory reach both layouts: L = 1024 with B = 512 runs by column, with
    // B = 1024 packed; L = 512 with B = 256 by column, with B = 512 packed.
    // Changing `rowsPerBatch > 1` to `rowsPerBatch > 0` in SingleRowIsPacked below makes every case run packed.
    // input: the cases of ProductCases with L <= 1024
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void ProductCases_SingleRowLevels_ReachBothLayoutsOfTheRows()
    {
        var packed = 0;
        var byColumn = 0;
        foreach (var row in ProductCases())
        {
            var level = (int)row[1];
            var blockSize = (uint)row[2];
            if (level > 1024)
            {
                continue;
            }

            if (SingleRowIsPacked(level, blockSize))
            {
                packed++;
            }
            else
            {
                byColumn++;
            }
        }

        Assert.True(packed > 0, "No single-row case runs packed.");
        Assert.True(byColumn > 0, "No single-row case runs by column.");
        Assert.True(SingleRowIsPacked(1024, 1024u) && !SingleRowIsPacked(1024, 512u));
        Assert.True(SingleRowIsPacked(512, 512u) && !SingleRowIsPacked(512, 256u));
    }

    private static bool SingleRowIsPacked(int level, uint blockSize)
    {
        var rowsPerBatch = Math.Max(1, (int)(blockSize >> (BitOperations.Log2((uint)level) - 1)));
        return rowsPerBatch > 1;
    }

    private sealed record OperandCase(string Name, uint[] A, uint[] B);

    // Operands that fill the level (A and B together have L words, so the product has L words and every coefficient
    // slot of the transform is used): random words, all ones (the largest coefficients, the CRT near its bound), and a
    // one-word B against an A of L - 1 words.
    private static List<OperandCase> CreateOperandCases(int level, int seed)
    {
        var rng = new Random(seed);
        var half = level / 2;
        return
        [
            new OperandCase("Random", RandomWords(rng, half), RandomWords(rng, half)),
            new OperandCase("AllOnes", Enumerable.Repeat(uint.MaxValue, half).ToArray(),
                Enumerable.Repeat(uint.MaxValue, half).ToArray()),
            new OperandCase("OneWord", RandomWords(rng, level - 1), RandomWords(rng, 1))
        ];
    }

    private static uint[] RandomWords(Random rng, int count)
    {
        var words = new uint[count];
        for (var i = 0; i < count; i++)
        {
            words[i] = (uint)rng.Next() | ((uint)rng.Next(0, 2) << 31);
        }

        words[count - 1] |= 0x80000000u;
        return words;
    }

    private static uint[] PrefixWithJunk(uint[] words)
    {
        var withPrefix = new uint[JunkWordsBeforeB + words.Length];
        for (var i = 0; i < JunkWordsBeforeB; i++)
        {
            withPrefix[i] = 0xDEADBEEFu;
        }

        words.CopyTo(withPrefix, JunkWordsBeforeB);
        return withPrefix;
    }

    // The kernels read the operand, the result and the difference buffer of the context only through the null check of
    // its non-nullable fields, so they hold the operand A and the result buffer.
    private static NttLevelProductTestKernels.AotContexts.NewtonRaphson BuildContext(
        GpuBigUInt operandA,
        GpuBigUInt result,
        in NttWorkspaceBuffers buffers) => new()
    {
        Operands = new NttLevelProductTestKernels.AotContexts.Operand
        {
            TargetOperand = operandA.ToProxy(),
            ResultBuffer = result.ToProxy()
        },
        Ntt = new NttLevelProductTestKernels.AotContexts.Ntt
        {
            TransformLength = buffers.TransformLength,
            ResidueCount = buffers.ResidueCount,
            InverseLength1 = buffers.InverseLength1,
            InverseLength2 = buffers.InverseLength2,
            InverseLength3 = buffers.InverseLength3,
            TwiddleFactors = new NttLevelProductTestKernels.AotContexts.TwiddleFactor
            {
                Forward = buffers.Twiddle.Forward,
                Inverse = buffers.Twiddle.Inverse
            }
        },
        Workspace = new NttLevelProductTestKernels.AotContexts.WorkspaceState
        {
            Iteration = new NttLevelProductTestKernels.AotContexts.IterationScratch
            {
                Diff = result.ToProxy()
            },
            NttScratch = new NttLevelProductTestKernels.AotContexts.NttConvolutionScratch
            {
                Product = new NttLevelProductTestKernels.AotContexts.NttResidues
                {
                    Words = buffers.ProductBuf.ToProxy()
                },
                Kept1 = new NttLevelProductTestKernels.AotContexts.NttResidues { Words = buffers.Kept1Buf.ToProxy() },
                Kept2 = new NttLevelProductTestKernels.AotContexts.NttResidues { Words = buffers.Kept2Buf.ToProxy() },
                TmpBuf = buffers.TmpBuf.ToProxy(),
                UncarriedLow = buffers.UncarriedLow.ToProxy(),
                UncarriedMid = buffers.UncarriedMid is { } uncarriedMid ? uncarriedMid.ToProxy() : default,
                UncarriedHigh = buffers.UncarriedHigh.ToProxy(),
                BlockCarries = buffers.BlockCarries.ToProxy()
            }
        }
    };

    private static BigInteger FromWords(ReadOnlySpan<uint> words) =>
        new(MemoryMarshal.AsBytes(words), isUnsigned: true, isBigEndian: false);
}
