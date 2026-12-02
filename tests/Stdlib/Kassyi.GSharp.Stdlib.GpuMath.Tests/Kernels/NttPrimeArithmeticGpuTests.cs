namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.Kernels;

/// <summary>
/// Runs <see cref="Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels.NttPrimeArithmetic.ReduceWord"/> on the GPU, since
/// the CPU tests run the C# body and not the transpiled device function.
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
