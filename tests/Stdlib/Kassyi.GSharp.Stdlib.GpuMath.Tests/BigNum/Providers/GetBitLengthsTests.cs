#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

/// <summary>
/// <see cref="KernelBasicMathHandler.GetBitLengths"/>: the bit lengths of two operands from one wait for the stream.
/// </summary>
[Category(TestCategory.Stdlib)]
[Collection(TestCollections.GlobalStateSequential)]
public class GetBitLengthsTests
{
    // (first bit length, first words, second bit length, second words): different lengths and widths on each side so a
    // swapped result word shows, zero on either side, and lengths on both sides of a word boundary.
    public static TheoryData<int, int, int, int> Cases() => new()
    {
        { 0, 1, 0, 1 },
        { 1, 1, 0, 4 },
        { 0, 4, 1, 1 },
        { 32, 2, 33, 3 },
        { 33, 3, 32, 2 },
        { 511, 16, 3, 16 },
        { 3, 16, 511, 16 },
        { 2048, 70, 1, 1 },
        { 1, 1, 2048, 70 },
    };

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Cases))]
    // mutant: KernelBasicMathHandler.cs GetBitLengths `secondBitLength = (int)(uint)(res >> 32)` -> `(int)(uint)res`
    // (the second length equals the first: every case with different lengths fails)
    // mutant: KernelBasicMathHandler.cs GetBitLengths `IntPtr.Add(resultPtr.Data, sizeof(uint))` -> `resultPtr.Data`
    // (the second kernel writes the first word: the first length becomes the larger of the two)
    public void GetBitLengths_TwoOperands_ReturnEachBitLength(
        int firstBits, int firstWords, int secondBits, int secondWords)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(1024, GpuExecutionEngine.GSharpAot);
        using var first = new GpuBigUInt(workspace, ToWords(Value(firstBits, 1), firstWords));
        using var second = new GpuBigUInt(workspace, ToWords(Value(secondBits, 2), secondWords));

        GSharpKernelProvider.Instance.KernelBasicMath.GetBitLengths(
            workspace, first, second, out var actualFirst, out var actualSecond);

        Assert.Equal(firstBits, actualFirst);
        Assert.Equal(secondBits, actualSecond);
    }

    // The plan of the walk over an exponent on the device comes from its bit length alone: no word of the exponent
    // is copied to the host. It equals the plan of the same words.
    // mutant: KernelAdvancedMathHandler.cs:ReadModPowExponentPlan `GetWideBitLength(workspace, exponent))` ->
    //         `GetWideBitLength(workspace, exponent) + 1)` (every row plans one bit more)
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(1, 16)]
    [InlineData(32, 1)]
    [InlineData(33, 2)]
    [InlineData(225, 8)]
    [InlineData(257, 16)]
    [InlineData(512, 16)]
    public void ReadModPowExponentPlan_ExponentOnTheDevice_EqualsThePlanOfItsWords(int bitLength, int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(1024, GpuExecutionEngine.GSharpAot);
        var exponentWords = ToWords(Value(bitLength, 3), words);
        using var exponent = new GpuBigUInt(workspace, exponentWords);

        var plan = KernelAdvancedMathHandler.ReadModPowExponentPlan(workspace, exponent);

        var expected = ModPowExponentPlan.Create(exponentWords);
        Assert.Equal(
            (expected.TopWord, expected.TopBit, expected.EffectiveWords, expected.LaunchCount),
            (plan.TopWord, plan.TopBit, plan.EffectiveWords, plan.LaunchCount));
    }

    // The second length is unsigned: a bit length of 2^31 (a buffer of 2^26 words whose last word is 0x80000000) or
    // more is not negative, and a negative length would plan the walk of the exponent 0.
    // mutant: KernelBasicMathHandler.cs UnpackBitLengths `secondBitLength = (long)(uint)(packed >> 32)` ->
    //         `secondBitLength = (int)(uint)(packed >> 32)` (2^31 and 2^32 - 1 become negative)
    // input: every row with a second length of 2^31 or more
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(3u, 5u, 3, 5L)]
    [InlineData(0u, 0u, 0, 0L)]
    [InlineData(512u, 0x7FFFFFFFu, 512, 2147483647L)]
    [InlineData(512u, 0x80000000u, 512, 2147483648L)]
    [InlineData(0u, 0xFFFFFFFFu, 0, 4294967295L)]
    public void UnpackBitLengths_ResultWords_KeepTheSecondLengthUnsigned(
        uint firstWord, uint secondWord, int firstBits, long secondBits)
    {
        KernelBasicMathHandler.UnpackBitLengths(
            ((ulong)secondWord << 32) | firstWord, out var actualFirst, out var actualSecond);

        Assert.Equal(firstBits, actualFirst);
        Assert.Equal(secondBits, actualSecond);
    }

    // A value of exactly `bitLength` bits with an irregular bit pattern (seeded).
    private static BigInteger Value(int bitLength, int seed)
    {
        if (bitLength == 0)
        {
            return BigInteger.Zero;
        }

        var bytes = new byte[(bitLength + 7) / 8 + 1];
        new Random(2673 + seed + bitLength).NextBytes(bytes);
        var value = new BigInteger(bytes, isUnsigned: true) & ((BigInteger.One << bitLength) - 1);
        return value | (BigInteger.One << (bitLength - 1));
    }

    private static uint[] ToWords(BigInteger value, int words)
    {
        var result = new uint[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (uint)(value >> (32 * i) & uint.MaxValue);
        }

        return result;
    }
}
