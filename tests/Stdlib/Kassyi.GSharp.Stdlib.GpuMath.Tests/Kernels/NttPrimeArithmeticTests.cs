using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.Kernels;

/// <summary>
/// Direct tests of the NTT prime helpers on the host. <see cref="NttPrimeArithmetic.ReduceWord"/> is plain integer
/// arithmetic, so the C# definition that the compiler transpiles is run as it is; the GPU run is in
/// <see cref="NttPrimeArithmeticGpuTests"/>.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class NttPrimeArithmeticTests
{
    public static TheoryData<uint> PrimeModuli =>
        [NttPrimeArithmetic.Prime1, NttPrimeArithmetic.Prime2, NttPrimeArithmetic.Prime3];

    /// <summary>
    /// Words around the multiples of the prime: 0, p - 1, p, 2p - 1, 2p and 2^32 - 1. The multiples are computed in
    /// 64 bits and a word is added only when it fits in 32 bits: for Prime1 and Prime2, which are above 2^31, neither
    /// 2p - 1 nor 2p fits; for Prime3 both do (0xFC000001 and 0xFC000002).
    /// </summary>
    internal static uint[] BoundaryWords(uint primeModulus)
    {
        var words = new List<uint> { 0u, primeModulus - 1u, primeModulus, uint.MaxValue };
        foreach (var multiple in new[] { 2UL * primeModulus - 1UL, 2UL * primeModulus })
        {
            if (multiple <= uint.MaxValue)
            {
                words.Add((uint)multiple);
            }
        }

        return [.. words];
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(PrimeModuli))]
    public void ReduceWord_BoundaryWords_IsTheRemainder(uint primeModulus)
    {
        foreach (var word in BoundaryWords(primeModulus))
        {
            var expected = (uint)(word % primeModulus);

            // For Prime3, the words 2p and 2^32 - 1 are at or above 2p, so only the second subtraction brings them
            // below p; the first one alone leaves them at p or above.
            // mutant: NttPrimeArithmetic.cu.cs:ReduceWord `return reduced >= primeModulus ? reduced - primeModulus : reduced;` -> `return reduced;`
            // mutant: NttPrimeArithmetic.cu.cs:ReduceWord `uint reduced = word >= primeModulus ? word - primeModulus : word;` -> `uint reduced = word;`
            Assert.True(expected == NttPrimeArithmetic.ReduceWord(word, primeModulus),
                $"ReduceWord({word}, {primeModulus}) is not the remainder");
        }
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(PrimeModuli))]
    public void ReduceWord_RandomWords_IsTheRemainder(uint primeModulus)
    {
        var random = new Random(2132);
        for (var iteration = 0; iteration < 100_000; iteration++)
        {
            var word = (uint)random.NextInt64(0, 1L << 32);
            var expected = (uint)(word % primeModulus);
            Assert.True(expected == NttPrimeArithmetic.ReduceWord(word, primeModulus),
                $"ReduceWord({word}, {primeModulus}) is not the remainder");
        }
    }
}
