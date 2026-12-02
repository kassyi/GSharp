namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.Kernels;

/// <summary>
/// Runs <see cref="Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels.NttPrimeArithmetic.ReduceWord"/> and
/// <see cref="Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels.NttPrimeArithmetic.ReconstructCrt3"/> on the GPU, since the
/// CPU tests run the C# body and not the transpiled device function (and the 64-bit high multiply of the Garner step is
/// inline PTX).
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class NttPrimeArithmeticGpuTests
{
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(NttPrimeArithmeticTests.PrimeModuli), MemberType = typeof(NttPrimeArithmeticTests))]
    public void ReduceWordKernel_BoundaryWords_IsTheRemainder(uint primeModulus)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();

        var words = NttPrimeArithmeticTests.BoundaryWords(primeModulus);
        var results = new uint[words.Length];

        NttPrimeArithmeticTestKernels.LaunchReduceWordKernel(
            words, results, words.Length, primeModulus, blockDimX: 32);

        for (var index = 0; index < words.Length; index++)
        {
            // The expected value is the remainder of the input word, not read back from the GPU.
            // mutant: NttPrimeArithmetic.cu.cs:ReduceWord `return reduced >= primeModulus ? reduced - primeModulus : reduced;` -> `return reduced;`
            Assert.True(words[index] % primeModulus == results[index],
                $"ReduceWordKernel({words[index]}, {primeModulus}) gave {results[index]}");
        }
    }

    /// <summary>
    /// The values whose residues exercise each branch of the Garner reconstruction: 0 and 1, the largest value below
    /// the product of the three primes, <c>P1 * P2</c> (<c>k3 = 1</c>, <c>k12 = 0</c>), <c>P1 * (P2 - 1)</c>
    /// (<c>k12 &gt;= P3</c>), and <c>2^64 - 1</c> and <c>2^64</c> (the carry of the 64-bit sum of the low part).
    /// </summary>
    internal static BigInteger[] CrtEdgeValues()
    {
        var p1 = (BigInteger)NttPrimeArithmetic.Prime1;
        var p2 = (BigInteger)NttPrimeArithmetic.Prime2;
        var p3 = (BigInteger)NttPrimeArithmetic.Prime3;
        return
        [
            BigInteger.Zero,
            BigInteger.One,
            p1 * p2 * p3 - 1,
            p1 * p2,
            p1 * (p2 - 1),
            (BigInteger.One << 64) - 1,
            BigInteger.One << 64,
        ];
    }

    // The three residues of a value below P1 * P2 * P3 are rebuilt into its three words: the expected words are the
    // words of the value itself, computed here with BigInteger and the residues taken as x mod p, not read from the GPU.
    // The edge values reach the branch of each step and the random values below 2^88 the general case.
    // mutant: NttPrimeArithmetic.cu.cs:ReconstructCrt3 `high = (uint)prodHi + (cLo < x12 ? 1u : 0u);` -> `high = (uint)prodHi;`
    //         (2^64 - 1 and 2^64: the carry of cLo is lost)
    // mutant: NttPrimeArithmetic.cu.cs:ReconstructCrt3 `uint v1Mod2 = v1 >= Prime2 ? v1 - Prime2 : v1;` -> `uint v1Mod2 = v1;`
    //         (the random values: v1 is above Prime2 for about a third of them)
    // `uint k12Mod3 = k12 >= Prime3 ? k12 - Prime3 : k12;` cannot be tested: ModMulBarrett takes an operand below 2^32
    // (the product stays below 2^32 * Prime3 and one conditional subtraction reduces it), so `uint k12Mod3 = k12;` gives
    // the same words for P1 * (P2 - 1), where k12 is above Prime3, and for every other value.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReconstructCrt3Kernel_EdgeAndRandomValues_MatchesBigIntegerCrt()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();

        var values = new List<BigInteger>(CrtEdgeValues());
        var random = new Random(2132);
        var buffer = new byte[11];
        for (var index = 0; index < 4096; index++)
        {
            random.NextBytes(buffer);
            values.Add(new BigInteger(buffer, isUnsigned: true));
        }

        var count = values.Count;
        var residues1 = new uint[count];
        var residues2 = new uint[count];
        var residues3 = new uint[count];
        for (var index = 0; index < count; index++)
        {
            residues1[index] = (uint)(values[index] % NttPrimeArithmetic.Prime1);
            residues2[index] = (uint)(values[index] % NttPrimeArithmetic.Prime2);
            residues3[index] = (uint)(values[index] % NttPrimeArithmetic.Prime3);
        }

        var low = new uint[count];
        var middle = new uint[count];
        var high = new uint[count];
        NttPrimeArithmeticTestKernels.LaunchReconstructCrt3Kernel(
            residues1, residues2, residues3, low, middle, high, count, gridDimX: 16, blockDimX: 256);

        for (var index = 0; index < count; index++)
        {
            var actual = ((BigInteger)high[index] << 64) | ((BigInteger)middle[index] << 32) | low[index];
            Assert.True(values[index] == actual, $"ReconstructCrt3 of the residues of {values[index]} gave {actual}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(NttPrimeArithmeticTests.PrimeModuli), MemberType = typeof(NttPrimeArithmeticTests))]
    public void ReduceWordKernel_RandomWords_IsTheRemainder(uint primeModulus)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();

        const int Count = 100_000;
        var random = new Random(2132);
        var words = new uint[Count];
        for (var index = 0; index < Count; index++)
        {
            words[index] = (uint)random.NextInt64(0, 1L << 32);
        }

        var results = new uint[Count];

        NttPrimeArithmeticTestKernels.LaunchReduceWordKernel(
            words, results, Count, primeModulus, gridDimX: 64, blockDimX: 256);

        for (var index = 0; index < Count; index++)
        {
            Assert.True(words[index] % primeModulus == results[index],
                $"ReduceWordKernel({words[index]}, {primeModulus}) gave {results[index]}");
        }
    }
}
