using System.Diagnostics.CodeAnalysis;
using Kassyi.GSharp.Core;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.Kernels;

[SkipSnapshotConsistency("Tested in NttPrimeArithmeticGpuTests")]
[ExcludeFromCodeCoverage]
public static partial class NttPrimeArithmeticTestKernels
{
    /// <summary>Applies <see cref="NttPrimeArithmetic.ReduceWord"/> to every word of <paramref name="words"/>.</summary>
    [GpuKernel]
    public static void ReduceWordKernel(uint[] words, uint[] results, int count, uint primeModulus)
    {
        Gpu.GridStrideLoop(count, index =>
        {
            results[index] = NttPrimeArithmetic.ReduceWord(words[index], primeModulus);
        });
    }
}
