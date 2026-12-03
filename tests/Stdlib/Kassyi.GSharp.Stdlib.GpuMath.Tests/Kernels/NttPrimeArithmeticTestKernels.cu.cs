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

    /// <summary>
    /// Applies <see cref="NttPrimeArithmetic.ReconstructCrt3"/> to the three residues of every value: the first
    /// residue modulo prime 1, the second modulo prime 2 and the third modulo prime 3.
    /// </summary>
    [GpuKernel]
    public static void ReconstructCrt3Kernel(
        uint[] residues1, uint[] residues2, uint[] residues3, uint[] low, uint[] middle, uint[] high, int count)
    {
        Gpu.GridStrideLoop(count, index =>
        {
            NttPrimeArithmetic.ReconstructCrt3(
                residues1[index], residues2[index], residues3[index],
                out uint lowWord, out uint middleWord, out uint highWord);
            low[index] = lowWord;
            middle[index] = middleWord;
            high[index] = highWord;
        });
    }
}
