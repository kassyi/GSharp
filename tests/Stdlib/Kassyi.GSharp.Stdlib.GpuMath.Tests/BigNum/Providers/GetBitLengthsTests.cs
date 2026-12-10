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
    // mutant: KernelBasicMathHandler.cs:UnpackBitLengths `secondBitLength = (long)(ulong)(packed >> 64);` ->
    //         `secondBitLength = (long)(ulong)packed;` (the second length equals the first: every case with
    //         different lengths fails)
    // mutant: KernelBasicMathHandler.cs:GetBitLengths `IntPtr.Add(resultPtr.Data, sizeof(ulong))` ->
    //         `resultPtr.Data` (the second kernel writes the first result: the first length becomes the larger of the
    //         two)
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

    // The bit length of a buffer whose word count is not a multiple of 32 (1, 3, 17, 33 words), with the top set bit at
    // different words and bits, and a zero buffer. The lanes past the last word of the warp must not take part in the
    // result: the kernel gives each thread a maximum of its own words (0 when it has none) and shuffles after the loop
    // with the full mask, so every lane read by the shuffle holds a defined value. A single run cannot prove that a
    // value read from a stopped lane is not undefined, so this test checks the shape (rows with the top word in lanes 0,
    // 2, 14 and 16 of the first warp and in lane 0 of the second, and a lone word) while the structure is what keeps
    // the value defined.
    // mutant: GpuBigIntCmpKernels.cu.cs:GetBitLengthKernel `for (uint offset = 16; offset > 0; offset /= 2)` ->
    //         `for (uint offset = 8; offset > 0; offset /= 2)` (lane 0 does not see lane 16: the rows with a top word
    //         of 16 or more report the length of the lower words)
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 32)]
    [InlineData(3, 0)]
    [InlineData(3, 1)]
    [InlineData(3, 33)]
    [InlineData(3, 65)]
    [InlineData(3, 96)]
    [InlineData(17, 0)]
    [InlineData(17, 1)]
    [InlineData(17, 33)]
    [InlineData(17, 480)]
    [InlineData(17, 512)]
    [InlineData(17, 513)]
    [InlineData(17, 544)]
    [InlineData(33, 0)]
    [InlineData(33, 1)]
    [InlineData(33, 33)]
    [InlineData(33, 513)]
    [InlineData(33, 1024)]
    [InlineData(33, 1025)]
    [InlineData(33, 1056)]
    public void GetBitLength_WordCountNotAMultipleOf32_ReturnsTheTopSetBit(int words, int bitLength)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();
        using var workspace = new GpuWorkspace(1024, GpuExecutionEngine.GSharpAot);
        using var operand = new GpuBigUInt(workspace, ToWords(Value(bitLength, 4), words));

        var provider = GSharpKernelProvider.Instance.KernelBasicMath;

        Assert.Equal(bitLength, provider.GetBitLength(workspace, operand));
        Assert.Equal(bitLength, provider.GetWideBitLength(workspace, operand));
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

    // The second length is unsigned and 64 bits wide: a bit length of 2^31 (a buffer of 2^26 words whose last word is
    // 0x80000000) or more is not negative, one of 2^32 (2^27 words) or more does not wrap, and a negative or wrapped
    // length would plan the walk of the exponent 0 or of a short exponent. The kernel counts in 64 bits too, but a
    // buffer of 2^27 words (512 MiB) is too large for the suite, so a mutant of the kernel's count
    // (`((ulong)i << 5) + bitLen` -> `(uint)(i * 32) + bitLen`) is not observed here; the split and the plan carry the
    // 64-bit value from there on, and their mutants turn these rows red.
    // mutant: KernelBasicMathHandler.cs:UnpackBitLengths `secondBitLength = (long)(ulong)(packed >> 64);` ->
    //         `secondBitLength = (long)(uint)(packed >> 64);` (the rows from 2^32 on wrap)
    // mutant: KernelBasicMathHandler.cs:UnpackBitLengths `secondBitLength = (long)(ulong)(packed >> 64);` ->
    //         `secondBitLength = (int)(ulong)(packed >> 64);` (the rows from 2^31 on are negative or wrap)
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(3UL, 5UL, 3, 5L)]
    [InlineData(0UL, 0UL, 0, 0L)]
    [InlineData(512UL, 0x7FFFFFFFUL, 512, 2147483647L)]
    [InlineData(512UL, 0x80000000UL, 512, 2147483648L)]
    [InlineData(0UL, 0xFFFFFFFFUL, 0, 4294967295L)]
    [InlineData(7UL, 0x100000000UL, 7, 4294967296L)]
    [InlineData(7UL, 0x100000001UL, 7, 4294967297L)]
    [InlineData(7UL, 0xFFFFFFFE0UL, 7, 68719476704L)] // 2^36 - 32: the longest exponent a buffer holds
    public void UnpackBitLengths_Result_KeepsTheSecondLengthUnsignedAndWide(
        ulong first, ulong second, int firstBits, long secondBits)
    {
        KernelBasicMathHandler.UnpackBitLengths(
            ((UInt128)second << 64) | first, out var actualFirst, out var actualSecond);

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
