using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.Kernels;

/// <summary>
/// Direct tests of the NTT prime helpers. <see cref="NttPrimeArithmetic.ReduceWord"/> is plain integer arithmetic, so
/// the C# definition that the compiler transpiles is run on the host.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class NttPrimeArithmeticTests
{
    public static TheoryData<uint> PrimeModuli =>
        [NttPrimeArithmetic.Prime1, NttPrimeArithmetic.Prime2, NttPrimeArithmetic.Prime3];

    // Words: 0, p - 1, p, 2p - 1, 2p (only when it fits in 32 bits), 2^32 - 1. For Prime3, 2p = 0xFC000002 is below
    // 2^32 - 1, so the last word needs both subtractions; for Prime1 and Prime2 it is below 2p.
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(PrimeModuli))]
    public void ReduceWord_BoundaryWords_IsTheRemainder(uint primeModulus)
    {
        var words = new List<uint> { 0u, primeModulus - 1u, primeModulus, 2u * primeModulus - 1u, uint.MaxValue };
        if (2UL * primeModulus <= uint.MaxValue)
        {
            words.Add(2u * primeModulus);
        }

        foreach (var word in words)
        {
            var expected = (uint)(word % primeModulus);

            // mutant: NttPrimeArithmetic.cu.cs:ReduceWord `return reduced >= primeModulus ? reduced - primeModulus : reduced;` -> `return reduced;`
            Assert.True(expected == NttPrimeArithmetic.ReduceWord(word, primeModulus),
                $"ReduceWord({word}, {primeModulus}) is not the remainder");
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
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
