using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Henicos.Benchmarks;

/// <summary>
/// Pure operand-word and NTT transform-length rules for <see cref="GpuBigIntNttProductBenchmark"/>.
/// </summary>
/// <remarks>
/// <c>Log2Points</c> labels the transform length <c>2^k</c> that a product had with 16-bit digits over two primes, so
/// that the operand widths, and with them the cases, stay the same as the inverse square root and the reciprocal move
/// to 32-bit digits over three primes, whose transform is half as long (<see cref="LiveTransformLengthFor"/>).
/// </remarks>
internal static class NttProductBenchmarkSizes
{
    internal const int MinLog2Points = 10;
    internal const int MaxLog2Points = 24;
    internal const int MaxModPowLog2Points = 16;
    internal const int InverseSqrtMarginWords = 2;
    internal const int ModPowExponentWords = 2;
    internal const int MaxNtt35OperandWords = 1 << 23;

    /// <summary>
    /// Computes the target bit precision <c>64 * n + 512</c> used by <see cref="NttProductKernel.Reciprocal"/>.
    /// </summary>
    internal static int ReciprocalTargetBits(int operandWords) => 64 * operandWords + 512;

    /// <summary>
    /// Computes the largest operand word count <c>n</c> whose baseline NTT transform length
    /// (<see cref="BaselineTransformLengthFor"/>) is <c>2^log2Points</c>.
    /// </summary>
    internal static int OperandWordsFor(NttProductKernel kernel, int log2Points)
    {
        var maxK = kernel == NttProductKernel.ModPow ? MaxModPowLog2Points : MaxLog2Points;
        if (log2Points < MinLog2Points || log2Points > maxK)
        {
            throw new ArgumentOutOfRangeException(
                nameof(log2Points),
                log2Points,
                $"Log2Points for {kernel} must be between {MinLog2Points} and {maxK}.");
        }

        var half = 1 << (log2Points - 1);
        return kernel switch
        {
            NttProductKernel.InverseSqrt => (half - 6) / 4,
            NttProductKernel.Reciprocal => (half - 32) / 5,
            NttProductKernel.ModPow => (half - 16) / 5,
            NttProductKernel.Multiply or NttProductKernel.Square =>
                (int)Math.Min(((1L << log2Points) * 35L) / 64L, MaxNtt35OperandWords),
            _ => throw new ArgumentOutOfRangeException(nameof(kernel), kernel, "Unknown NTT product kernel.")
        };
    }

    /// <summary>
    /// Queries the live <c>GpuMath</c> launcher for the NTT transform length that <paramref name="kernel"/> runs at
    /// <paramref name="operandWords"/> words: 32-bit digits over three primes for the inverse square root and the
    /// reciprocal, 16-bit digits over two primes for the modular exponentiation.
    /// </summary>
    internal static int LiveTransformLengthFor(NttProductKernel kernel, int operandWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(operandWords, 1);
        return kernel switch
        {
            NttProductKernel.InverseSqrt =>
                CooperativeMegaKernelLauncher.TransformLengthFor32(
                    CooperativeMegaKernelLauncher.InverseSqrtMegaProductWords(operandWords, InverseSqrtMarginWords)),
            NttProductKernel.Reciprocal =>
                CooperativeMegaKernelLauncher.TransformLengthFor32(
                    CooperativeMegaKernelLauncher.ReciprocalMegaProductWords(
                        operandWords, ReciprocalTargetBits(operandWords))),
            NttProductKernel.ModPow =>
                CooperativeMegaKernelLauncher.TransformLengthFor16(
                    CooperativeMegaKernelLauncher.ModPowMegaProductWords(operandWords)),
            NttProductKernel.Multiply or NttProductKernel.Square =>
                Ntt35ConvolutionLauncher.TransformLengthFor35(2 * operandWords),
            _ => throw new ArgumentOutOfRangeException(nameof(kernel), kernel, "Unknown NTT product kernel.")
        };
    }

    /// <summary>
    /// Queries the live <c>GpuMath</c> launcher for the baseline NTT transform length of <paramref name="kernel"/> at
    /// <paramref name="operandWords"/> words, the <c>2^Log2Points</c> that labels the case: the length of 16-bit
    /// digits over two primes, which is also the live length of every kernel but the inverse square root and the
    /// reciprocal (twice theirs).
    /// </summary>
    internal static int BaselineTransformLengthFor(NttProductKernel kernel, int operandWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(operandWords, 1);
        return kernel switch
        {
            NttProductKernel.InverseSqrt =>
                CooperativeMegaKernelLauncher.TransformLengthFor16(
                    CooperativeMegaKernelLauncher.InverseSqrtMegaProductWords(operandWords, InverseSqrtMarginWords)),
            NttProductKernel.Reciprocal =>
                CooperativeMegaKernelLauncher.TransformLengthFor16(
                    CooperativeMegaKernelLauncher.ReciprocalMegaProductWords(
                        operandWords, ReciprocalTargetBits(operandWords))),
            _ => LiveTransformLengthFor(kernel, operandWords)
        };
    }

    internal static int WorkspaceWordsFor(NttProductKernel kernel, int operandWords) => kernel switch
    {
        NttProductKernel.Reciprocal => ReciprocalTargetBits(operandWords) / 32 + 1,
        NttProductKernel.Multiply or NttProductKernel.Square => 2 * operandWords,
        NttProductKernel.InverseSqrt => operandWords + InverseSqrtMarginWords,
        _ => operandWords
    };
}
