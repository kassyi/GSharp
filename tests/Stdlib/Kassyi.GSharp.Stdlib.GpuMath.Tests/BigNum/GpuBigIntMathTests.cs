namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// Buffer checks, signed addition, resizing shifts and powers of ten of <see cref="GpuBigIntMath"/>.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class GpuBigIntMathTests : IDisposable
{
    private readonly GpuTestWorkspace _testWorkspace;

    public GpuBigIntMathTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(4096, GpuExecutionEngine.GSharpAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose() => _testWorkspace.Dispose();

    /// <summary>
    /// Operation name and the word counts of (left, right, result): a result one word narrower than the minimum of the
    /// method, from each operand that sets the minimum. Wider results and operands of different widths are accepted
    /// (DirectMethodWidthTests).
    /// </summary>
    public static TheoryData<string, int, int, int> MismatchedSizes() => new()
    {
        // At least the wider operand
        { "Add", 5, 4, 4 },
        { "Add", 4, 5, 4 },
        { "BitwiseOr", 5, 4, 4 },
        { "BitwiseOr", 4, 5, 4 },
        { "BitwiseXor", 5, 4, 4 },
        { "BitwiseXor", 4, 5, 4 },

        // At least the minuend, the narrower operand, the modulus, the product
        { "Sub", 5, 4, 4 },
        { "BitwiseAnd", 4, 5, 3 },
        { "Gcd", 5, 4, 3 },
        { "ModInverse", 4, 5, 4 },
        { "Mul", 4, 4, 7 },

        // Unary operations: (operand, -, result)
        { "DivideByUInt32", 4, 0, 3 },
        { "ShiftLeft", 4, 0, 3 },
        { "ShiftRight", 4, 0, 3 },
        { "BitwiseNot", 4, 0, 3 },
        { "BitwiseNot", 4, 0, 5 }
    };

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [MemberData(nameof(MismatchedSizes))]
    public void Operations_MismatchedBufferSizes_ThrowArgumentException(string operation, int leftWords, int rightWords, int resultWords)
    {
        // A result narrower than the minimum is rejected on the host instead of running the kernel past a buffer.
        // mutant: GpuBigIntMath.cs ThrowIfResultNarrower `<` -> `<=` (every row but BitwiseNot fails to throw)
        using var left = new GpuBigUInt(Workspace, Words(leftWords, 7u));
        using var right = new GpuBigUInt(Workspace, Words(Math.Max(rightWords, 1), 3u));
        using var result = new GpuBigUInt(Workspace, Math.Max(resultWords, 1));

        Action call = operation switch
        {
            "Add" => () => GpuBigIntMath.Add(left, right, result),
            "Sub" => () => GpuBigIntMath.Sub(left, right, result),
            "BitwiseAnd" => () => GpuBigIntMath.BitwiseAnd(left, right, result),
            "BitwiseOr" => () => GpuBigIntMath.BitwiseOr(left, right, result),
            "BitwiseXor" => () => GpuBigIntMath.BitwiseXor(left, right, result),
            "Gcd" => () => GpuBigIntMath.Gcd(left, right, result),
            "ModInverse" => () => GpuBigIntMath.ModInverse(left, right, result),
            "DivideByUInt32" => () => GpuBigIntMath.DivideByUInt32(left, 3u, result),
            "ShiftLeft" => () => GpuBigIntMath.ShiftLeft(left, 3, result),
            "ShiftRight" => () => GpuBigIntMath.ShiftRight(left, 3, result),
            "BitwiseNot" => () => GpuBigIntMath.BitwiseNot(left, result),
            "Mul" => () => GpuBigIntMath.Mul(left, right, result),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation."),
        };

        Assert.Throws<ArgumentException>(call);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(5, 3)]
    [InlineData(-5, -3)]
    [InlineData(5, -3)]
    [InlineData(-5, 3)]
    [InlineData(3, -5)]
    [InlineData(-3, 5)]
    [InlineData(5, -5)]
    [InlineData(-5, 5)]
    [InlineData(0, 0)]
    public void AddSignedMagnitude_SignTable_MatchesBigIntegerSum(int leftValue, int rightValue)
    {
        // The magnitude and the returned sign are those of the BigInteger sum. BigInteger has no negative zero, so a
        // zero sum (equal magnitudes with opposite signs, -5 + 5) must return false.
        // mutant: BigIntWideOps.cs AddSigned `negated ? bNegative : aNegative` -> `aNegative` (3 + -5, -3 + 5)
        // mutant: BigIntWideOps.cs AddSigned `!isZero && (...)` -> `(...)` (-5 + 5)
        using var left = new GpuBigUInt(Workspace, Words(2, (uint)Math.Abs(leftValue)));
        using var right = new GpuBigUInt(Workspace, Words(2, (uint)Math.Abs(rightValue)));
        using var result = new GpuBigUInt(Workspace, 2);

        var negative = GpuBigIntMath.AddSignedMagnitude(left, leftValue < 0, right, rightValue < 0, result);

        var sum = leftValue + rightValue;
        Assert.Equal((new BigInteger(Math.Abs(sum)), sum < 0), (result.ToBigInteger(), negative));
    }

    // Pairs at both ends of the 1- and 2-word ranges; the first, second, fourth, eighth and ninth differ by half the
    // range or more, where the top bit of the wrapping difference a - b has the opposite value.
    public static TheoryData<int, ulong, ulong> IsLessThanPairs => new()
    {
        { 1, 0x8000_0000ul, 0ul },
        { 1, 0ul, 0x8000_0001ul },
        { 1, 0xFFFF_FFFFul, 0ul },
        { 1, 0ul, 0xFFFF_FFFFul },
        { 1, 3ul, 5ul },
        { 1, 5ul, 3ul },
        { 1, 7ul, 7ul },
        { 2, 0x8000_0000_0000_0000ul, 1ul },
        { 2, 1ul, 0xFFFF_FFFF_0000_0000ul },
        { 2, 0x1_0000_0000ul, 0xFFFF_FFFFul }
    };

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(IsLessThanPairs))]
    public void IsLessThan_AnyPairOfTheWidth_MatchesUnsignedComparison(int words, ulong leftValue, ulong rightValue)
    {
        // The answer is the unsigned order for every pair of the width, also when the operands differ by half the
        // range or more.
        // mutant: GpuBigIntMath.cs IsLessThanCore `< 0` -> `<= 0` (7 < 7)
        // mutant: GpuBigIntMath.cs IsLessThanCore back to the top bit of `Sub` (0x80000000 < 0, 0 < 0x80000001)
        using var left = GpuBigUInt.FromBigInteger(Workspace, leftValue, words);
        using var right = GpuBigUInt.FromBigInteger(Workspace, rightValue, words);

        Assert.Equal(leftValue < rightValue, GpuBigIntMath.IsLessThan(left, right));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(IsLessThanPairs))]
    public void IsLessThan_CpuFallback_MatchesUnsignedComparison(int words, ulong leftValue, ulong rightValue)
    {
        // The CPU provider answers through BigInteger.CompareTo of the unsigned values; the same pairs as on CUDA.
        // mutant: GpuBigIntMath.cs IsLessThanCore back to the top bit of `Sub` (0x80000000 < 0, 0 < 0x80000001)
        // ForceCpuFallback is AsyncLocal, so the override cannot leak into other tests.
        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            using var workspace = new GpuWorkspace(64);
            using var left = GpuBigUInt.FromBigInteger(workspace, leftValue, words);
            using var right = GpuBigUInt.FromBigInteger(workspace, rightValue, words);

            Assert.Equal(leftValue < rightValue, GpuBigIntMath.IsLessThan(left, right));
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(40)]
    [InlineData(-40)]
    [InlineData(64)]
    public void ShiftAndResize_AliasedSourceAndResult_MatchesBigIntegerShift(int shift)
    {
        // Shifting a value in place: 2048 words are two blocks of 1024 threads, each thread one word. This row checks
        // the aliased range through the temporary copy; the in-place race of the words that a later stride round
        // reads after an earlier round wrote them needs several rounds, see the multi-round aliased test below.
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore temporary copy or launch removed (red here)
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore `return` removed (the host path shifts a second time)
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore `Overlaps(...)` -> `!Overlaps(...)`: not red on this row with
        //         the grid launch (two blocks each read and write their own words)
        const int Words = 2048;
        var value = RandomValue(seed: 598, Words);
        using var buffer = GpuBigUInt.FromBigInteger(Workspace, value, Words);

        GpuBigIntMath.ShiftAndResize(buffer, shift, buffer);

        Assert.Equal(Shifted(value, shift, Words), buffer.ToBigInteger());
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(8193, 1, 8193)]
    [InlineData(8193, -45, 8193)]
    [InlineData(16385, 32 * 3 + 31, 20000)]
    [InlineData(100000, 13, 100000)]
    [InlineData(100000, -31, 100000)]
    [InlineData(100000, 32 * 40 + 1, 99000)]
    public void ShiftAndResize_SeveralStrideRounds_MatchesBigIntegerShift(int sourceWords, int shift, int resultWords)
    {
        // One SM caps the grid at 8 blocks of 1024 threads, so a thread runs the stride loop more than once.
        // mutant: GpuBigFloatKernels.cu.cs:FloatNormalizeKernel `GridStrideLoop` replaced by an explicit loop whose
        //         stride is one word too long: red
        // mutant: GpuBigFloatKernels.cu.cs:FloatNormalizeKernel drop the block offset from the start: red
        var value = RandomValue(seed: 2135, sourceWords);
        var savedSmCount = Workspace.DeviceSmCount;
        Workspace.DeviceSmCount = 1;
        try
        {
            using var source = GpuBigUInt.FromBigInteger(Workspace, value, sourceWords);
            using var result = new GpuBigUInt(Workspace, Enumerable.Repeat(uint.MaxValue, resultWords).ToArray());
            var blockDim = (uint)Math.Min(1024, Math.Max(32, (resultWords + 31) / 32 * 32));
            var gridDim = GpuBigIntMath.ShiftGridDim(resultWords, blockDim, Workspace.DeviceSmCount);

            // Witness: the threads of the grid cover fewer words than the result has
            Assert.True(resultWords > (long)gridDim * blockDim);

            GpuBigIntMath.ShiftAndResize(source, shift, result);

            Assert.Equal(Shifted(value, shift, resultWords), result.ToBigInteger());
        }
        finally
        {
            Workspace.DeviceSmCount = savedSmCount;
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(20000, 32 * 3 + 1)]
    [InlineData(20000, 13)]
    [InlineData(100000, 32 * 40 + 5)]
    [InlineData(100000, -32 * 3 - 31)]
    public void ShiftAndResize_AliasedSeveralStrideRounds_MatchesBigIntegerShift(int words, int shift)
    {
        // One SM caps the grid at 8 blocks, so a later round of a left shift reads words that an earlier round wrote
        // when the kernel runs in place; the temporary copy for the aliased range prevents that.
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore `Overlaps(...)` -> `!Overlaps(...)`: red on all four rows
        //         (the 2048-word row above stays green under it; two blocks do not race)
        var value = RandomValue(seed: 2136, words);
        var savedSmCount = Workspace.DeviceSmCount;
        Workspace.DeviceSmCount = 1;
        try
        {
            using var buffer = GpuBigUInt.FromBigInteger(Workspace, value, words);

            GpuBigIntMath.ShiftAndResize(buffer, shift, buffer);

            Assert.Equal(Shifted(value, shift, words), buffer.ToBigInteger());
        }
        finally
        {
            Workspace.DeviceSmCount = savedSmCount;
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 32, 4, 1)]
    [InlineData(1024, 1024, 4, 1)]
    [InlineData(1025, 1024, 4, 2)]
    [InlineData(5000, 1024, 4, 5)]
    [InlineData(100000, 1024, 4, 32)]
    [InlineData(100000, 1024, 100, 98)]
    [InlineData(2_000_000, 1024, 48, 384)]
    [InlineData(5000, 1024, 0, 5)]
    public void ShiftGridDim_ResultWords_OneBlockPerBlockDimUpToSmLimit(
        int words, uint blockDim, int smCount, int expected)
    {
        // The launch is a grid of blocks over the words, capped at 8 blocks per SM; up to a block of words stay in one.
        // mutant: GpuBigIntMath.cs:ShiftGridDim `ShiftBlocksPerSm` 8 -> 1 / `Math.Min` -> `Math.Max`
        Assert.Equal((uint)expected, GpuBigIntMath.ShiftGridDim(words, blockDim, smCount));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(5000, 0, 5000)]
    [InlineData(5000, 1, 5000)]
    [InlineData(5000, 31, 5000)]
    [InlineData(5000, 32 * 7, 5000)]
    [InlineData(5000, -32 * 7 - 5, 5000)]
    [InlineData(5000, 32 * 7 + 13, 4000)]
    [InlineData(5000, -13, 6000)]
    [InlineData(100000, 13, 100000)]
    [InlineData(100000, -31, 100000)]
    [InlineData(100000, 32 * 40 + 1, 99000)]
    [InlineData(100000, -32 * 40, 101000)]
    public void ShiftAndResize_MultiBlockGrid_MatchesBigIntegerShift(int sourceWords, int shift, int resultWords)
    {
        // More than 1024 result words launch a grid of several blocks that stride over the words together.
        // mutant: GpuBigFloatKernels.cu.cs:FloatNormalizeKernel `GridStrideLoop` replaced by an explicit loop that
        //         starts every block at its thread index, without the block offset (every block writes the first
        //         block's words, the rest keep the prefill): red
        // Here every thread runs the loop once (the grid is 384 blocks on 48 SMs); the stride itself is checked by
        // the several-rounds tests below.
        // equivalent mutant: GpuBigIntMath.cs:ShiftGridDim result forced to 1: the grid of one block strides over
        //         every word, so the value is the same and only the time shows it
        var value = RandomValue(seed: 2133, sourceWords);
        using var source = GpuBigUInt.FromBigInteger(Workspace, value, sourceWords);
        using var result = new GpuBigUInt(Workspace, Enumerable.Repeat(uint.MaxValue, resultWords).ToArray());
        var blockDim = (uint)Math.Min(1024, Math.Max(32, (resultWords + 31) / 32 * 32));

        // Witness: the launch is a grid of more than one block
        Assert.True(GpuBigIntMath.ShiftGridDim(resultWords, blockDim, Workspace.DeviceSmCount) > 1);

        GpuBigIntMath.ShiftAndResize(source, shift, result);

        Assert.Equal(Shifted(value, shift, resultWords), result.ToBigInteger());
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(5000, 13)]
    [InlineData(5000, -45)]
    [InlineData(100000, 32 * 3 + 1)]
    [InlineData(100000, -32 * 3 - 31)]
    public void ShiftAndResize_MultiBlockGridAliased_MatchesBigIntegerShift(int words, int shift)
    {
        // The same range as source and result takes the temporary copy; a grid of blocks then reads the copy only.
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore `Overlaps(...)` -> `!Overlaps(...)` (the grid shifts in place)
        var value = RandomValue(seed: 2134, words);
        using var buffer = GpuBigUInt.FromBigInteger(Workspace, value, words);

        GpuBigIntMath.ShiftAndResize(buffer, shift, buffer);

        Assert.Equal(Shifted(value, shift, words), buffer.ToBigInteger());
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(40, 8)]
    [InlineData(-40, 8)]
    [InlineData(0, 8)]
    [InlineData(64, 8)]
    [InlineData(-64, 8)]
    [InlineData(40, 4)]
    [InlineData(-40, 12)]
    public void ShiftAndResize_CpuFallback_MatchesBigIntegerShift(int shift, int resultWords)
    {
        // The host path shifts left for a positive amount and right for a negative one, truncated or zero-extended to
        // the result size.
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore copy removed; :ShiftAndResizeCore `val << signedBitShift` -> `val >> signedBitShift`,
        //         `val >> -signedBitShift` -> `val << -signedBitShift` / `val >> +signedBitShift`
        // mutant: GpuBigIntMath.cs:ShiftAndResizeCore / :ShiftAndResizeCore WriteLimbs or upload removed
        // ForceCpuFallback is AsyncLocal, so the override cannot leak into other tests.
        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            using var workspace = new GpuWorkspace(64);
            const int SourceWords = 8;
            var value = RandomValue(seed: 599, SourceWords);
            using var source = GpuBigUInt.FromBigInteger(workspace, value, SourceWords);
            using var result = new GpuBigUInt(workspace, resultWords);

            // FromBigInteger returns its staging array to ArrayPool with the value in it, and the host path rents an array
            // of the same size: put a different pattern there, so the shift must read the source from the device.
            var stale = System.Buffers.ArrayPool<uint>.Shared.Rent(SourceWords);
            Array.Fill(stale, 0xDEAD_BEEFu);
            System.Buffers.ArrayPool<uint>.Shared.Return(stale);

            GpuBigIntMath.ShiftAndResize(source, shift, result);

            Assert.Equal(Shifted(value, shift, resultWords), result.ToBigInteger());
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NormalizeToMsb_ZeroSource_ClearsPrefilledResult()
    {
        // A zero source has no top bit: the result is cleared and the shift and bit count are 0.
        // mutant: GpuBigIntMath.cs:NormalizeToMsbCore `ClearMemoryAsync(resultBuffer...)` removed
        using var source = new GpuBigUInt(Workspace, 4);
        using var result = new GpuBigUInt(Workspace, Enumerable.Repeat(uint.MaxValue, 6).ToArray());

        var shift = GpuBigIntMath.NormalizeToMsb(source, result, out var actualBits);

        Assert.Equal((0, 0, BigInteger.Zero), (shift, actualBits, result.ToBigInteger()));
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(10)]
    [InlineData(5000)]
    [InlineData(12345)]
    public void Pow10_ResultHasMinimalWords(int exponent)
    {
        // 10^e is exact and trimmed to the words its bit length needs.
        // mutant: GpuBigIntMath.cs:MulAndTrim `(actualBits + 31) / 32` -> `(actualBits + 31) * 32`
        var expected = BigInteger.Pow(10, exponent);
        using var power = GpuBigIntMath.Pow10(Workspace, exponent);

        Assert.Equal((expected, (int)((expected.GetBitLength() + 31) / 32)), (power.ToBigInteger(), power.NumWords));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Pow10_MaxExponent_IsAccepted()
    {
        // The largest documented exponent is accepted; one more is rejected. 10^50,000,000 has about 5.2 million words
        // (under a second on an RTX 3070 Ti); the value is checked by its bit length (log2(10) * e, rounded up).
        // mutant: GpuBigIntMath.cs:Pow10 `exponent > MaxPow10Exponent` -> `exponent >= MaxPow10Exponent`
        const int MaxExponent = 50_000_000;
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuBigIntMath.Pow10(Workspace, MaxExponent + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuBigIntMath.Pow10(Workspace, -1));

        using var power = GpuBigIntMath.Pow10(Workspace, MaxExponent);

        var expectedBits = (int)Math.Ceiling(MaxExponent * Math.Log2(10));
        Assert.Equal(expectedBits, power.GetBitLength());
    }

    private static uint[] Words(int count, uint low)
    {
        var words = new uint[count];
        words[0] = low;
        return words;
    }

    private static BigInteger RandomValue(int seed, int words)
    {
        var random = new Random(seed);
        var bytes = new byte[words * 4];
        random.NextBytes(bytes);
        bytes[^1] |= 0x80;
        return new BigInteger(bytes, isUnsigned: true, isBigEndian: false);
    }

    private static BigInteger Shifted(BigInteger value, int shift, int resultWords)
    {
        var shifted = shift >= 0 ? value << shift : value >> -shift;
        return shifted % (BigInteger.One << (32 * resultWords));
    }
}
