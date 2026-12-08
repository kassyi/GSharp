using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;
using static Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms.FermatTestMath;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

/// <summary>
/// <see cref="KernelAdvancedMathHandler.Square"/> with a caller-owned <see cref="Ntt35ConvolutionLauncher.NttSquareScratch"/>,
/// and the squaring path of <see cref="KernelAdvancedMathHandler.Mul(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)"/>
/// that now runs through it. Expected squares come from <see cref="BigInteger"/>.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Stdlib)]
public class KernelAdvancedMathSquareTests
{
    // 1 / 3 words: the shortest transforms; 128 / 129: on both sides of the shared-row transform (m <= 512 coefficients);
    // 257 / 1000 / 4096: two-pass transforms, 4096 words with several carry chunks of 1024 words.
    public static TheoryData<int> OperandWords => [1, 3, 128, 129, 257, 1000, 4096];

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(OperandWords))]
    public void Square_OwnedScratch_MatchesBigIntegerAcrossReuses(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(2 * words);
        var handler = GSharpKernelProvider.Instance.KernelAdvancedMath;
        using var scratch = Ntt35ConvolutionLauncher.NttSquareScratch.Allocate(workspace, words);
        using var result = new GpuBigUInt(workspace, 2 * words);
        var random = new Random(647 * 10_000 + words);

        // Three squares through the same scratch: a random value, all-ones words (a carry through every word of the
        // product) and another random value, so state left in the scratch by one square would corrupt the next.
        // mutant: Ntt35ConvolutionLauncher.cs Square `LaunchFusedSquareNttHost(...)` removed
        // mutant: Ntt35ConvolutionLauncher.cs Square `2 * operand.NumWords` -> `operand.NumWords` (high half not written)
        for (var round = 0; round < 3; round++)
        {
            var operandWords = round == 1 ? AllOnes(words) : RandomWords(random, words);
            using var operand = new GpuBigUInt(workspace, operandWords);

            handler.Square(workspace, operand, result, scratch);

            var expected = FromWords(operandWords);
            Assert.True(expected * expected == FromWords(result.ToHostWords(workspace)),
                $"words={words} round={round} seed={647 * 10_000 + words}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(OperandWords))]
    public void Mul_SameOperand_StillSquaresThroughRentedScratch(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(2 * words);
        var operandWords = RandomWords(new Random(648 * 10_000 + words), words);
        using var operand = new GpuBigUInt(workspace, operandWords);
        using var result = new GpuBigUInt(workspace, 2 * words);

        // GpuBigIntMath.Mul with one buffer as both operands takes the squaring path (behavior unchanged).
        // mutant: KernelAdvancedMathHandler.cs Mul `Ntt35ConvolutionLauncher.Square(workspace, leftOperand, resultBuffer, scratch);` removed
        GpuBigIntMath.Mul(operand, operand, result);

        var expected = FromWords(operandWords);
        Assert.Equal(expected * expected, FromWords(result.ToHostWords(workspace)));
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(OperandWords))]
    public void Multiply_OwnedScratch_MatchesBigIntegerAcrossReuses(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(2 * words);
        var handler = GSharpKernelProvider.Instance.KernelAdvancedMath;
        using var scratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * words);
        using var result = new GpuBigUInt(workspace, 2 * words);
        var random = new Random(649 * 10_000 + words);

        // Three products through the same scratch, the second of two all-ones values (a carry through every word).
        // mutant: Ntt35ConvolutionLauncher.cs Multiply `LaunchFusedMultiplyNttHost(...)` removed
        for (var round = 0; round < 3; round++)
        {
            var leftWords = round == 1 ? AllOnes(words) : RandomWords(random, words);
            var rightWords = round == 1 ? AllOnes(words) : RandomWords(random, words);
            using var left = new GpuBigUInt(workspace, leftWords);
            using var right = new GpuBigUInt(workspace, rightWords);

            handler.Multiply(workspace, left, right, result, scratch);

            Assert.True(FromWords(leftWords) * FromWords(rightWords) == FromWords(result.ToHostWords(workspace)),
                $"words={words} round={round} seed={649 * 10_000 + words}");
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(OperandWords))]
    public void Square_SharedMultiplyScratch_MatchesBigIntegerAcrossInterleavedMultiplyAndSquare(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(2 * words);
        var handler = GSharpKernelProvider.Instance.KernelAdvancedMath;
        using var scratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 2 * words);
        using var result = new GpuBigUInt(workspace, 2 * words);
        var random = new Random(651 * 10_000 + words);

        var leftWords = RandomWords(random, words);
        var rightWords = AllOnes(words);
        using var left = new GpuBigUInt(workspace, leftWords);
        using var right = new GpuBigUInt(workspace, rightWords);

        handler.Multiply(workspace, left, right, result, scratch);
        Assert.Equal(FromWords(leftWords) * FromWords(rightWords), FromWords(result.ToHostWords(workspace)));

        handler.Square(workspace, left, result, scratch);
        Assert.Equal(FromWords(leftWords) * FromWords(leftWords), FromWords(result.ToHostWords(workspace)));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Mul_DifferentOperands_StillMultipliesThroughRentedScratch()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(1100);
        var random = new Random(650);
        var leftWords = RandomWords(random, 1000);
        var rightWords = RandomWords(random, 100);
        using var left = new GpuBigUInt(workspace, leftWords);
        using var right = new GpuBigUInt(workspace, rightWords);
        using var result = new GpuBigUInt(workspace, 1100);

        // Operands of different lengths: the scratch is sized by the product (behavior unchanged).
        // mutant: KernelAdvancedMathHandler.cs Mul `Ntt35ConvolutionLauncher.Multiply(...)` removed
        GpuBigIntMath.Mul(left, right, result);

        Assert.Equal(FromWords(leftWords) * FromWords(rightWords), FromWords(result.ToHostWords(workspace)));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Multiply_FactorsOfAnotherProductLength_Throw()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(64);
        var handler = GSharpKernelProvider.Instance.KernelAdvancedMath;
        using var scratch = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 32);
        using var left = new GpuBigUInt(workspace, 16);
        using var right = new GpuBigUInt(workspace, 17);
        using var result = new GpuBigUInt(workspace, 33);

        var exception = Assert.Throws<ArgumentException>(() => handler.Multiply(workspace, left, right, result, scratch));
        Assert.Equal("scratch", exception.ParamName);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Square_OperandOfAnotherLength_Throws()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(64);
        var handler = GSharpKernelProvider.Instance.KernelAdvancedMath;
        using var scratch = Ntt35ConvolutionLauncher.NttSquareScratch.Allocate(workspace, 16);
        using var operand = new GpuBigUInt(workspace, 17);
        using var result = new GpuBigUInt(workspace, 34);

        // The transform length and carry chunks were sized for 16-word operands.
        var exception = Assert.Throws<ArgumentException>(() => handler.Square(workspace, operand, result, scratch));
        Assert.Equal("operand", exception.ParamName);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void NttSquareScratch_BeyondTheTransformLimit_Throws()
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(64);

        // 2^23 + 1 words square to more than 2^24 words, past the 2^25-coefficient transform; rejected before allocating.
        Assert.Throws<ArgumentException>(() =>
            Ntt35ConvolutionLauncher.NttSquareScratch.Allocate(workspace, (1 << 23) + 1));
    }

    private static uint[] RandomWords(Random random, int words)
    {
        var bytes = new byte[words * 4];
        random.NextBytes(bytes);
        var result = new uint[words];
        Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
        return result;
    }

    private static uint[] AllOnes(int words)
    {
        var result = new uint[words];
        Array.Fill(result, uint.MaxValue);
        return result;
    }
}

internal static class GpuBigUIntTestExtensions
{
    /// <summary>Copies all words of a buffer to the host.</summary>
    public static uint[] ToHostWords(this GpuBigUInt value, GpuWorkspace workspace)
    {
        var words = new uint[value.NumWords];
        workspace.Provider.CopyDeviceToHost(words, value.DevicePointer, value.NumWords, workspace.Stream);
        return words;
    }
}
