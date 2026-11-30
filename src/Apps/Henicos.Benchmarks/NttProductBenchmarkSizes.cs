using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Henicos.Benchmarks;

/// <summary>
/// Pure operand-word and NTT transform-length rules for <see cref="GpuBigIntNttProductBenchmark"/>.
/// </summary>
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
    /// Computes the largest operand word count <c>n</c> whose baseline NTT transform length is <c>2^log2Points</c>.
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
    /// Queries the live <c>GpuMath</c> launcher for the baseline NTT transform length of <paramref name="kernel"/>
    /// at <paramref name="operandWords"/> words.
    /// </summary>
    internal static int LiveTransformLengthFor(NttProductKernel kernel, int operandWords)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(operandWords, 1);
        return kernel switch
        {
            NttProductKernel.InverseSqrt =>
                CooperativeMegaKernelLauncher.TransformLengthFor(
                    CooperativeMegaKernelLauncher.InverseSqrtMegaProductWords(operandWords, InverseSqrtMarginWords)),
            NttProductKernel.Reciprocal =>
                CooperativeMegaKernelLauncher.TransformLengthFor(
                    CooperativeMegaKernelLauncher.ReciprocalMegaProductWords(
                        operandWords, ReciprocalTargetBits(operandWords))),
            NttProductKernel.ModPow =>
                CooperativeMegaKernelLauncher.TransformLengthFor(
                    CooperativeMegaKernelLauncher.ModPowMegaProductWords(operandWords)),
            NttProductKernel.Multiply or NttProductKernel.Square =>
                Ntt35ConvolutionLauncher.TransformLengthFor35(2 * operandWords),
            _ => throw new ArgumentOutOfRangeException(nameof(kernel), kernel, "Unknown NTT product kernel.")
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
