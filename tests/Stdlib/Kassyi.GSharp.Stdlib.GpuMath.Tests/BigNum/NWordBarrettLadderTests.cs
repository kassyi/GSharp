using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1):
// - Every cut of a step matches NWordBarrettReference: the product a, h·r (its word 2n + 1 is 0), the quotient view q,
//   q·M and the remainder before the correction; after the correction the step leaves x·y mod M and x² mod M, with the
//   top word of the remainder 0. n = 33 to 35 run the transform length 64; at 35, 70 and 280 the square and h·r run
//   different transform lengths.
// - A remainder two moduli above the residue (the deficit 2 input) is corrected: the reference's deficit is asserted
//   first as the witness.
// - Long chains (3000 squares) and steps whose temporary buffers and NTT scratch are filled with 0xFFFFFFFF between
//   steps agree with a BigInteger model: no step reads what an earlier step left.
// - The final reduction gives TempResult mod modulus for 31, 32, 33 and 32n - 1 leading zero bits (modulus 1), and
//   changes nothing for 0; the initial reduction takes a base of n words (up to beta^n - 1 >= M) below M.
// - The ladder owns its buffers: they come back when it is disposed, and a base of another width is refused.
// Every expected value is computed from the BigInteger values that the test holds.
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class NWordBarrettLadderTests
{
    private const uint PoisonWord = 0xFFFFFFFFu;

    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `highProduct.BorrowWords(n + 1, n)` -> `BorrowWords(n, n)` and
    // -> `BorrowWords(n + 2, n)` (q is beta times too large or too small: the Quotient check fails)
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `product.BorrowWords(n - 1, n + 1)` -> `BorrowWords(n, n + 1)`
    // (the view is out of range, the constructor throws) and -> `BorrowWords(n - 1, n)` (h·r throws on the word count)
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `product.BorrowWords(0, n + 1)` -> `BorrowWords(0, n)`
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `quotientProduct.BorrowWords(0, n + 1)` -> `BorrowWords(0, n)`
    // mutant: NWordBarrettLadder.cs:SubtractQuotientMultiple `subtract: true` -> `subtract: false`
    // mutant: NWordBarrettLadder.cs:Multiply `_tempResult.CopyFrom(_remainder, numWords: NumWords)` -> `NumWords - 1`
    // mutant: NWordBarrettLadder.cs:Square `_tempBase.CopyFrom(_remainder, numWords: NumWords)` -> `NumWords - 1`
    // mutant: NWordBarrettLadder.cs:Square `_tempBase.CopyFrom(_remainder, numWords: NumWords)`
    // -> `_tempResult.CopyFrom`
    // input: every row
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1, 0)]
    [InlineData(1, 31)]
    [InlineData(2, 0)]
    [InlineData(2, 31)]
    [InlineData(33, 0)]
    [InlineData(33, 31)]
    [InlineData(34, 0)]
    [InlineData(34, 31)]
    [InlineData(35, 0)]
    [InlineData(35, 31)]
    [InlineData(64, 0)]
    [InlineData(64, 31)]
    [InlineData(70, 0)]
    [InlineData(70, 31)]
    [InlineData(280, 0)]
    [InlineData(280, 31)]
    public void Steps_OperandsBelowTheNormalizedModulus_MatchTheReferenceAtEveryCut(int words, int leadingZeros)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(words);
        var random = new Random(5000 + words * 37 + leadingZeros);
        var modulus = RandomWithBitLength(random, 32 * words - leadingZeros);
        var normalized = modulus << leadingZeros;
        var reciprocal = NWordBarrettReference.Reciprocal(normalized, words);
        using var ladder = CreateLadder(workspace, modulus, BigInteger.Zero, words);
        var x1 = RandomBelow(random, normalized);
        var x2 = RandomBelow(random, normalized);
        var top = normalized - 1;
        var operands = new[] { (x1, x2), (top, top), (top, x1), (BigInteger.Zero, x2) };

        foreach (var (x, y) in operands)
        {
            var label = $"n {words}, lz {leadingZeros}, modulus {modulus:X}, x {x:X}, y {y:X}";
            Write(workspace, ladder.TempResult, x);
            Write(workspace, ladder.TempBase, y);
            ladder.MultiplyProduct();
            CheckCuts(ladder, x * y, normalized, reciprocal, label + " (multiply)");

            ladder.Multiply();

            // The step leaves x·y mod M in n words, and the corrected remainder has its top word 0.
            Assert.True(x * y % normalized == ladder.TempResult.ToBigInteger(), label + ": TempResult");
            Assert.True(x * y % normalized == ladder.Remainder.ToBigInteger(), label + ": corrected remainder");

            Write(workspace, ladder.TempBase, y);
            ladder.SquareProduct();
            CheckCuts(ladder, y * y, normalized, reciprocal, label + " (square)");

            ladder.Square();

            Assert.True(y * y % normalized == ladder.TempBase.ToBigInteger(), label + ": TempBase");
            Assert.True(y * y % normalized == ladder.Remainder.ToBigInteger(), label + ": corrected remainder");
        }
    }

    // mod = 2^(32n) - 2^(16n) + 1 and base = mod - 3: (mod - 3)^2 = 9 + k·mod is the input whose estimate falls two
    // moduli short, so the correction subtracts M twice.
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `highProduct.BorrowWords(n + 1, n)` -> `BorrowWords(n, n)` and
    // -> `BorrowWords(n + 2, n)`
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `product.BorrowWords(0, n + 1)` -> `BorrowWords(0, n)`
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `quotientProduct.BorrowWords(0, n + 1)` -> `BorrowWords(0, n)`
    // mutant: NWordBarrettLadder.cs:SubtractQuotientMultiple `subtract: true` -> `subtract: false`
    // mutant: GpuBigIntDivRemKernels.cu.cs:NWordBarrettMaxCorrections `= 2` -> `= 1` (the read throws: a deficit of 2
    // is reported)
    // input: every row
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(34)]
    [InlineData(64)]
    public void Square_InputTwoModuliShort_CorrectsTwiceToNine(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(words);
        var modulus = (BigInteger.One << (32 * words)) - (BigInteger.One << (16 * words)) + 1;
        var baseValue = modulus - 3;

        // Coverage witness: the reference estimate of (mod - 3)^2 is two moduli short.
        var reference = NWordBarrettReference.Reduce(
            baseValue * baseValue, modulus, NWordBarrettReference.Reciprocal(modulus, words), words);
        Assert.Equal(2, reference.Deficit);

        using var ladder = CreateLadder(workspace, modulus, baseValue, words);
        ladder.Square();

        Assert.Equal(new BigInteger(9), ladder.TempBase.ToBigInteger());
    }

    // mutant: NWordBarrettLadder.cs:Square `_tempBase.CopyFrom(_remainder, numWords: NumWords)` -> `NumWords - 1`
    // mutant: NWordBarrettLadder.cs:Square `_tempBase.CopyFrom(_remainder, numWords: NumWords)`
    // -> `_tempResult.CopyFrom`
    // input: every row
    // A Stress test: 15000 steps in all, about 8 s. Every mutant above also fails the shorter step tests of this class.
    [SkippableTheory]
    [Category(TestCategory.Stress)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(33)]
    [InlineData(64)]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(1024)]
    public void Square_ThreeThousandTimes_MatchesBigIntegerSquares(int words)
    {
        const int Squares = 3000;
        const int CheckEvery = 1000;
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(words);
        var random = new Random(5100 + words);
        var modulus = RandomWithBitLength(random, 32 * words - 5);
        var normalized = modulus << 5;
        var baseValue = RandomWithBitLength(random, 32 * words);
        using var ladder = CreateLadder(workspace, modulus, baseValue, words);
        var expected = baseValue % normalized;

        for (var i = 1; i <= Squares; i++)
        {
            ladder.Square();
            expected = expected * expected % normalized;
            if (i % CheckEvery == 0)
            {
                Assert.True(expected == ladder.TempBase.ToBigInteger(), $"n {words}: square {i}");
            }
        }
    }

    // The temporary buffers (a, h·r, q·M, rem) and every buffer of the two NTT scratches are filled with 0xFFFFFFFF
    // after each step. TempResult and TempBase are the state and M and r the constants that the steps read, so they are
    // not filled.
    // mutant: NWordBarrettLadder.cs:Multiply `_tempResult.CopyFrom(_remainder, numWords: NumWords)` -> `NumWords - 1`
    // input: every row (the top word of the result keeps the value of the step before)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(33)]
    [InlineData(35)]
    [InlineData(64)]
    [InlineData(280)]
    [InlineData(512)]
    [InlineData(1024)]
    public void Steps_TemporaryBuffersPoisonedBetweenSteps_MatchBigIntegerModel(int words)
    {
        const int Steps = 64;
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(words);
        var random = new Random(5200 + words);
        var modulus = RandomWithBitLength(random, 32 * words - 3);
        var normalized = modulus << 3;
        var baseValue = RandomWithBitLength(random, 32 * words);
        using var ladder = CreateLadder(workspace, modulus, baseValue, words);
        var result = RandomBelow(random, normalized);
        Write(workspace, ladder.TempResult, result);
        var power = baseValue % normalized;

        for (var i = 0; i < Steps; i++)
        {
            Poison(workspace, ladder);
            if (i % 2 == 0)
            {
                ladder.Multiply();
                result = result * power % normalized;
            }
            else
            {
                ladder.Square();
                power = power * power % normalized;
            }

            Poison(workspace, ladder);
            Assert.True(result == ladder.TempResult.ToBigInteger(), $"n {words}: TempResult after step {i}");
            Assert.True(power == ladder.TempBase.ToBigInteger(), $"n {words}: TempBase after step {i}");
        }
    }

    // ((x << lz) mod M) >> lz = x mod modulus, for x < M; a is filled with 0xFFFFFFFF first, so the shift must write
    // every word of it.
    // mutant: NWordBarrettLadder.cs:ReduceFinal `GpuBigIntMath.ShiftLeft(_tempResult, lz, _product)` -> `lz - 1`
    // mutant: NWordBarrettLadder.cs:ReduceFinal `GpuBigIntMath.ShiftRight(_remainderLow, lz, _tempResult)` -> `lz - 1`
    // mutant: NWordBarrettLadder.cs:ReduceFinal `NWordBarrett.Correct(_remainder, _constants.Modulus)` -> removed
    // input: x = modulus and x = (2^lz - 1)·modulus, whose a = k·M the estimate puts one modulus short (the remainder M
    // shifts back to the modulus instead of 0); the random and the M - 1 inputs need no correction
    // input: the shifts, every row with leading zero bits
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 31)]
    [InlineData(2, 0)]
    [InlineData(2, 31)]
    [InlineData(2, 32)]
    [InlineData(2, 33)]
    [InlineData(2, 63)]
    [InlineData(33, 0)]
    [InlineData(33, 31)]
    [InlineData(33, 32)]
    [InlineData(33, 33)]
    [InlineData(33, 32 * 33 - 1)]
    [InlineData(64, 31)]
    [InlineData(64, 32)]
    [InlineData(64, 33)]
    [InlineData(64, 32 * 64 - 1)]
    public void ReduceFinal_ResultBelowTheNormalizedModulus_LeavesTheResidueOfTheModulus(int words, int leadingZeros)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(words);
        var random = new Random(5300 + words * 41 + leadingZeros);
        var modulus = RandomWithBitLength(random, 32 * words - leadingZeros);
        var normalized = modulus << leadingZeros;
        using var ladder = CreateLadder(workspace, modulus, BigInteger.Zero, words);

        var inputs = new List<BigInteger>
        {
            normalized - 1, RandomBelow(random, normalized), BigInteger.One, BigInteger.Zero,
        };
        if (leadingZeros > 0)
        {
            // Multiples of the modulus below M: a = k·M exactly.
            inputs.Add(modulus);
            inputs.Add(((BigInteger.One << leadingZeros) - 1) * modulus);
        }

        if (leadingZeros > 0 && words > 1 && !modulus.IsOne)
        {
            // Coverage witness: for x = modulus the estimate of a = M is one short, so the correction runs. (n = 1 and
            // the modulus 1 have no such input: h is all of a, or a = k·2^(32n - 1) is a multiple of beta^(n - 1).)
            var reference = NWordBarrettReference.Reduce(
                normalized, normalized, NWordBarrettReference.Reciprocal(normalized, words), words);
            Assert.Equal(1, reference.Deficit);
        }

        foreach (var x in inputs)
        {
            Write(workspace, ladder.TempResult, x);
            Fill(workspace, ladder.Product);

            ladder.ReduceFinal();

            var actual = ladder.TempResult.ToBigInteger();
            Assert.True(
                x % modulus == actual,
                $"n {words}, lz {leadingZeros}, modulus {modulus:X}, x {x:X}: reduced to {actual:X}");
        }
    }

    // base = 2^(32n) - 1 with mod = 2^(32n - 1) + 1 lies above M: without the initial reduction the quotient of the
    // first step does not fit its n words. A random base below beta^n and one below M are reduced too.
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `NWordBarrett.Correct(remainder, modulus)` -> removed
    // input: the base 2^(32n) - 1
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(33)]
    public void Constructor_BaseAboveTheModulus_ReducesTheBaseAndSetsTheResultToOne(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(words);
        var random = new Random(5400 + words);
        var beta = BigInteger.One << (32 * words);
        var modulus = (beta >> 1) + 1;

        foreach (var baseValue in new[] { beta - 1, RandomBelow(random, beta), RandomBelow(random, modulus) })
        {
            using var ladder = CreateLadder(workspace, modulus, baseValue, words);

            Assert.True(baseValue % modulus == ladder.TempBase.ToBigInteger(), $"n {words}, base {baseValue:X}");
            Assert.Equal(BigInteger.One, ladder.TempResult.ToBigInteger());
        }
    }

    // M, r, the result, the base, a, h·r, q·M and rem (8 buffers) and two NTT scratches are live while the ladder
    // lives, and all of them come back when it is disposed. x·y, x² and q·M share one scratch; sharing it does not
    // change any value (an optimization of memory only), so the count of live buffers is what pins it: a ladder with
    // a third scratch fails the first check.
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `_highProductScratch = highProductScratch;`
    // -> `_highProductScratch = productScratch;` (the h·r scratch is never freed: 10 buffers stay live)
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder
    // `highProductScratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * n + 2);` -> the same
    // line followed by a third `Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * n)` (10 more
    // live buffers)
    // Removing one Dispose call of Dispose does not build: the ownership analyzer (GSH0022) reports the field.
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_LadderOfSixtyFourWords_ReturnsEveryBuffer()
    {
        const int Words = 64;
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(Words);
        var random = new Random(5500);
        var modulus = RandomWithBitLength(random, 32 * Words - 7);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, Words));
        using var gpuBase = new GpuBigUInt(workspace, ToWords(RandomWithBitLength(random, 32 * Words), Words));
        var before = workspace.GetMemoryStatistics();

        var ladder = new NWordBarrettLadder(NWordBarrett.ComputeConstants(gpuModulus), gpuBase);
        var during = workspace.GetMemoryStatistics();
        var scratchBuffers = CountBuffers(ladder.ProductScratch) + CountBuffers(ladder.HighProductScratch);
        ladder.Dispose();
        var after = workspace.GetMemoryStatistics();

        Assert.Equal(before.LiveBuffers + 8 + scratchBuffers, during.LiveBuffers);
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
        Assert.Equal(before.LiveWords, after.LiveWords);
    }

    // The constants stay with the caller when the constructor throws, so this test disposes them.
    // mutant: NWordBarrettLadder.cs:NWordBarrettLadder `if (baseValue.NumWords != n)` -> `if (baseValue.NumWords < 0)`
    // (the copy of n words from a 3-word base throws ArgumentOutOfRangeException instead)
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Constructor_BaseNarrowerThanTheModulus_ThrowsArgumentException()
    {
        const int Words = 4;
        CudaCapability.EnsureGpuAvailable();
        using var workspace = NewWorkspace(Words);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords((BigInteger.One << 127) + 1, Words));
        using var gpuBase = new GpuBigUInt(workspace, Words - 1);
        using var constants = NWordBarrett.ComputeConstants(gpuModulus);

        Assert.Throws<ArgumentException>(() => new NWordBarrettLadder(constants, gpuBase));
    }

    // Reads every cut of SubtractQuotientMultiple after the product a was computed.
    private static void CheckCuts(
        NWordBarrettLadder ladder, BigInteger a, BigInteger normalized, BigInteger reciprocal, string label)
    {
        var words = ladder.NumWords;
        var expected = NWordBarrettReference.Reduce(a, normalized, reciprocal, words);
        Assert.True(a == ladder.Product.ToBigInteger(), label + ": a");

        ladder.SubtractQuotientMultiple();

        // h·r has 2n + 2 words and is below beta^(2n + 1): its top word is 0.
        var highProduct = ladder.HighProduct.ToBigInteger();
        Assert.True(expected.Product == highProduct, label + ": h·r");
        Assert.True(highProduct >> (32 * (2 * words + 1)) == 0, label + ": top word of h·r");
        Assert.True(expected.Quotient == ladder.Quotient.ToBigInteger(), label + ": q");
        Assert.True(expected.Quotient * normalized == ladder.QuotientProduct.ToBigInteger(), label + ": q·M");

        // The remainder before the correction is a - q·M = (a mod M) + deficit·M.
        Assert.True(expected.Remainder == ladder.Remainder.ToBigInteger(), label + ": remainder");
    }

    private static NWordBarrettLadder CreateLadder(
        GpuWorkspace workspace, BigInteger modulus, BigInteger baseValue, int words)
    {
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));
        using var gpuBase = new GpuBigUInt(workspace, ToWords(baseValue, words));
        var constants = NWordBarrett.ComputeConstants(gpuModulus);
        try
        {
            return new NWordBarrettLadder(constants, gpuBase);
        }
        catch
        {
            constants.Dispose();
            throw;
        }
    }

    private static GpuWorkspace NewWorkspace(int words) =>
        new(Math.Max(4096, words * 16), GpuExecutionEngine.GSharpAot);

    private static int CountBuffers(Ntt35ConvolutionLauncher.NttProductScratch scratch) =>
        scratch.OperandA.Length + scratch.OperandB.Length + scratch.TmpBufs.Length + 1;

    private static void Poison(GpuWorkspace workspace, NWordBarrettLadder ladder)
    {
        Fill(workspace, ladder.Product);
        Fill(workspace, ladder.HighProduct);
        Fill(workspace, ladder.QuotientProduct);
        Fill(workspace, ladder.Remainder);
        var scratches = new[] { ladder.ProductScratch, ladder.HighProductScratch };
        foreach (var scratch in scratches)
        {
            foreach (var buffer in scratch.OperandA
                         .Concat(scratch.OperandB)
                         .Concat(scratch.TmpBufs)
                         .Append(scratch.BlockCarries))
            {
                Fill(workspace, buffer);
            }
        }
    }

    private static void Fill(GpuWorkspace workspace, GpuBigUInt buffer)
    {
        var words = new uint[buffer.NumWords];
        Array.Fill(words, PoisonWord);
        workspace.Provider.CopyHostToDevice(buffer.DevicePointer, words, words.Length, workspace.Stream);
    }

    private static void Write(GpuWorkspace workspace, GpuBigUInt target, BigInteger value) =>
        workspace.Provider.CopyHostToDevice(
            target.DevicePointer, ToWords(value, target.NumWords), target.NumWords, workspace.Stream);

    private static uint[] ToWords(BigInteger value, int words)
    {
        var result = new uint[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (uint)(value & uint.MaxValue);
            value >>= 32;
        }

        return result;
    }

    // A value of exactly the given bit length (at least 1).
    private static BigInteger RandomWithBitLength(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        var value = new BigInteger(bytes) & ((BigInteger.One << bits) - 1);
        return value | (BigInteger.One << (bits - 1));
    }

    private static BigInteger RandomBelow(Random random, BigInteger bound)
    {
        var bytes = new byte[bound.GetByteCount(isUnsigned: true) + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        return new BigInteger(bytes) % bound;
    }
}
