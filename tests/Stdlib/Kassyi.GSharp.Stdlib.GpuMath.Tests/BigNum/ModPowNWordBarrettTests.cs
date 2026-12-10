namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1), all through the public GpuBigIntDivRem.ModPow:
// - For every width n and leading zero count lz of the modulus, the ladder returns BigInteger.ModPow for the modulus
//   shapes 2^(bits - 1), 2^(bits - 1) + 1, 2^bits - 1 and a random odd number of bits = 32n - lz bits, the bases 0,
//   m - 1 and 2^(32n) - 1 (at or above the modulus: the initial reduction) and exponents from 0 to 2^64 - 1, in
//   exponent buffers of 1, 2 and n words. lz = 32n - 1 is the modulus 1, where every power is 0.
// - n below 33 words (1024 bits or less) goes to the ladder only with PolyAlgorithmThreshold = 0, which every row sets.
// - Two fixed inputs need the most corrections: D2 (mod = 2^(32n) - 2^(16n) + 1, b = mod - 3, e = 2) leaves a
//   remainder two moduli above the residue, and BM (mod = 2^(32n - 1) + 1, b = 2^(32n) - 1, e = 2) needs the initial
//   reduction of a base above the modulus. Both powers are 9.
// Every expected value is computed from the BigInteger values that the test holds.
//
// mutant: ModPowZeroSyncController.cs:ExecuteLadder `buffers.ReduceFinal();` -> removed
//   (red: the modulus 1 rows and every row with lz other than 0)
// mutant: NWordBarrettLadder.cs:NWordBarrettLadder `NWordBarrett.Correct(remainder, modulus);` -> removed
//   (red: BM, whose base is above the modulus)
// mutant: NWordBarrett.cs:ComputeConstants `GpuBigIntMath.ShiftLeftUnchecked(modulus, leadingZeroBits, normalized);`
//   -> `GpuBigIntMath.ShiftLeftUnchecked(modulus, 0, normalized);` (red: the rows with lz other than 0)
// mutant: GpuBigIntDivRemKernels.cu.cs `public const int NWordBarrettMaxCorrections = 2;` -> `= 1;`
//   (red: D2, which needs two corrections)
// mutant: NWordBarrettLadder.cs:NWordBarrettLadder `highProduct.BorrowWords(n + 1, n)` -> `BorrowWords(n, n)` and
//   -> `BorrowWords(n + 2, n)` (red: almost every row)
// mutant: NWordBarrettLadder.cs:ReduceFinal `GpuBigIntMath.ShiftRight(_remainderLow, lz, _tempResult);`
//   -> `GpuBigIntMath.ShiftRight(_remainderLow, lz - 1, _tempResult);` (red: the rows with lz other than 0)
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ModPowNWordBarrettTests
{
    private static readonly BigInteger[] SmallExponents = [0, 1, 2, 3, 65537, ulong.MaxValue];

    private static readonly BigInteger[] LargeExponents = [0, 1, 65537, ulong.MaxValue];

    // lz = 32, 33 do not exist for n = 1, and lz = 31 is 32n - 1 there.
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 0)]
    [InlineData(1, 31)]
    [InlineData(2, 0)]
    [InlineData(2, 31)]
    [InlineData(2, 32)]
    [InlineData(2, 33)]
    [InlineData(2, 63)]
    [InlineData(3, 0)]
    [InlineData(3, 31)]
    [InlineData(3, 32)]
    [InlineData(3, 33)]
    [InlineData(3, 95)]
    [InlineData(33, 0)]
    [InlineData(33, 31)]
    [InlineData(33, 32)]
    [InlineData(33, 33)]
    [InlineData(33, 1055)]
    [InlineData(34, 0)]
    [InlineData(34, 31)]
    [InlineData(34, 32)]
    [InlineData(34, 33)]
    [InlineData(34, 1087)]
    [InlineData(35, 0)]
    [InlineData(35, 31)]
    [InlineData(35, 32)]
    [InlineData(35, 33)]
    [InlineData(35, 1119)]
    [InlineData(40, 0)]
    [InlineData(40, 31)]
    [InlineData(40, 32)]
    [InlineData(40, 33)]
    [InlineData(40, 1279)]
    public void ModPow_SmallWidthEveryShape_MatchesBigInteger(int numWords, int leadingZeroBits) =>
        RunMatrix(numWords, leadingZeroBits, allShapes: true, SmallExponents);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(64, 0)]
    [InlineData(64, 31)]
    [InlineData(70, 0)]
    [InlineData(70, 31)]
    [InlineData(256, 0)]
    [InlineData(256, 31)]
    [InlineData(280, 0)]
    [InlineData(280, 31)]
    [InlineData(512, 0)]
    [InlineData(512, 31)]
    [InlineData(1024, 0)]
    [InlineData(1024, 31)]
    public void ModPow_LargeWidthEveryShape_MatchesBigInteger(int numWords, int leadingZeroBits) =>
        RunMatrix(numWords, leadingZeroBits, allShapes: true, LargeExponents);

    // The other leading zero counts at the large widths: the shapes 2^(bits - 1) and random, the base m - 1, e = 65537.
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(64, 32)]
    [InlineData(64, 33)]
    [InlineData(64, 2047)]
    [InlineData(70, 32)]
    [InlineData(70, 33)]
    [InlineData(70, 2239)]
    [InlineData(256, 32)]
    [InlineData(256, 33)]
    [InlineData(256, 8191)]
    [InlineData(280, 32)]
    [InlineData(280, 33)]
    [InlineData(280, 8959)]
    [InlineData(512, 32)]
    [InlineData(512, 33)]
    [InlineData(512, 16383)]
    [InlineData(1024, 32)]
    [InlineData(1024, 33)]
    [InlineData(1024, 32767)]
    public void ModPow_LargeWidthOtherLeadingZeros_MatchesBigInteger(int numWords, int leadingZeroBits) =>
        RunMatrix(numWords, leadingZeroBits, allShapes: false, [65537]);

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("D2", 4)]
    [InlineData("D2", 8)]
    [InlineData("D2", 34)]
    [InlineData("D2", 64)]
    [InlineData("BM", 4)]
    [InlineData("BM", 8)]
    [InlineData("BM", 34)]
    [InlineData("BM", 64)]
    public void ModPow_InputNeedingTheMostCorrections_ReturnsNine(string form, int numWords)
    {
        CudaCapability.EnsureGpuAvailable();
        var totalBits = numWords * 32;
        var modValue = form == "D2"
            ? (BigInteger.One << totalBits) - (BigInteger.One << (totalBits / 2)) + 1
            : (BigInteger.One << (totalBits - 1)) + 1;
        var baseValue = form == "D2" ? modValue - 3 : (BigInteger.One << totalBits) - 1;
        // Witness: the power is 9 by the BigInteger reference as well, so the form is what the comment says.
        Assert.Equal(new BigInteger(9), BigInteger.ModPow(baseValue, 2, modValue));

        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        workspace.PolyAlgorithmThreshold = 0;

        Assert.Equal(new BigInteger(9), Run(workspace, numWords, baseValue, 2, 1, modValue));
        workspace.ThrowIfDeviceErrors();
    }

    private static void RunMatrix(int numWords, int leadingZeroBits, bool allShapes, BigInteger[] exponents)
    {
        CudaCapability.EnsureGpuAvailable();
        var totalBits = numWords * 32;
        var bits = totalBits - leadingZeroBits;
        using var workspace = new GpuWorkspace(Math.Max(4096, numWords * 16), GpuExecutionEngine.GSharpAot);
        workspace.PolyAlgorithmThreshold = 0;

        var moduli = Moduli(bits, allShapes, new Random(numWords * 100_000 + leadingZeroBits));
        if (leadingZeroBits == totalBits - 1)
        {
            Assert.Equal(BigInteger.One, Assert.Single(moduli));
        }

        var failures = new List<string>();
        var row = 0;
        foreach (var modValue in moduli)
        {
            BigInteger[] bases = allShapes ? [0, modValue - 1, (BigInteger.One << totalBits) - 1] : [modValue - 1];
            foreach (var baseValue in bases)
            {
                foreach (var exponent in exponents)
                {
                    // Exponent buffers of 1, 2 and n words in turn, at least as wide as the exponent.
                    int[] widths = [1, 2, numWords];
                    var expWords = Math.Max(widths[row++ % widths.Length], ExponentWords(exponent));
                    // The base is reduced first: .NET 10.0.16 BigInteger.ModPow throws ArgumentOutOfRangeException for
                    // the modulus 2^(32(n - 1)) (33 words and up) with a base of n full words and an exponent of 2 or
                    // more. The reduced base gives the same power.
                    var expected = BigInteger.ModPow(baseValue % modValue, exponent, modValue);
                    var actual = Run(workspace, numWords, baseValue, exponent, expWords, modValue);
                    if (actual != expected)
                    {
                        failures.Add($"mod 0x{modValue:x}, base 0x{baseValue:x}, exp {exponent} in {expWords} words");
                    }
                }
            }
        }

        Assert.Empty(failures);
        workspace.ThrowIfDeviceErrors();
    }

    private static BigInteger Run(
        GpuWorkspace workspace, int numWords, BigInteger baseValue, BigInteger exponent, int expWords,
        BigInteger modValue)
    {
        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, numWords);
        using var gpuExponent = GpuBigUInt.FromBigInteger(workspace, exponent, expWords);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, numWords);
        using var result = new GpuBigUInt(workspace, numWords);
        GpuBigIntDivRem.ModPow(gpuBase, gpuExponent, gpuMod, result);
        return result.ToBigInteger();
    }

    // The distinct moduli of exactly `bits` bits among 2^(bits - 1), 2^(bits - 1) + 1, 2^bits - 1 and a random odd
    // number (only the first and the random one when allShapes is false).
    private static List<BigInteger> Moduli(int bits, bool allShapes, Random random)
    {
        var top = BigInteger.One << (bits - 1);
        var randomOdd = top | ZeroSyncOperands.GenerateFullWidthBigInteger(random, bits + 8) % top | BigInteger.One;
        BigInteger[] candidates = allShapes ? [top, top + 1, (top << 1) - 1, randomOdd] : [top, randomOdd];
        var moduli = new List<BigInteger>();
        foreach (var candidate in candidates)
        {
            if (candidate.GetBitLength() == bits && !moduli.Contains(candidate))
            {
                moduli.Add(candidate);
            }
        }

        return moduli;
    }

    private static int ExponentWords(BigInteger exponent) =>
        Math.Max(1, (int)((exponent.GetBitLength() + 31) / 32));
}
