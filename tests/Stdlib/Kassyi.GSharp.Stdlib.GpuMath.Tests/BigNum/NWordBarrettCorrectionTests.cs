using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1):
// - The correction takes a remainder of n + 1 words in [0, 3M) to [0, M) with the top word 0: k * M + t -> t for
//   k = 0, 1, 2 and t = 0, M - 1 and a random value, at n = 1, 4, 33 and 1024. A random modulus has its top bit set
//   half of the time; the rows with a fixed normalized modulus (2^(32n-1) + 5 and all ones) reach the remainders whose
//   top word is 1 or 2 (2M + t >= 2^(32n)) in every run.
// - The limit is exactly 2: k = 3 is reported (not "corrected" by a third subtraction) and a negative remainder is
//   reported (not corrected by adding M), both as InvalidOperationException naming the kernel at the next read.
// - The report survives a CUDA graph replay: after the read that consumed the capture's own request, only the replay
//   can make the next read throw.
// Every expected value is computed from the BigInteger values that the test holds.
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class NWordBarrettCorrectionTests
{
    private const string KernelName = "NWordBarrettCorrectionKernel";

    // mutant: GpuBigIntDivRemKernels.cu.cs:NWordBarrettMaxCorrections `= 2` -> `= 1` (k = 2 is reported)
    // input: k = 2 in every row
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 2)]
    [InlineData(33, 0)]
    [InlineData(33, 1)]
    [InlineData(33, 2)]
    [InlineData(1024, 0)]
    [InlineData(1024, 1)]
    [InlineData(1024, 2)]
    public void Correct_RemainderWithinTwoModuliOfTheResidue_ReturnsTheResidue(int words, int moduli)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var random = new Random(3000 + words * 3 + moduli);
        var modulus = RandomWords(random, words);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));

        foreach (var residue in new[] { BigInteger.Zero, modulus - 1, RandomBelow(random, modulus) })
        {
            var remainder = residue + moduli * modulus;
            using var gpuRemainder = new GpuBigUInt(workspace, ToWords(remainder, words + 1));

            NWordBarrett.Correct(gpuRemainder, gpuModulus);

            // The read throws when the kernel reported a failure, and the value is the residue with the top word 0.
            Assert.Equal(residue, gpuRemainder.ToBigInteger());
        }
    }

    // A modulus with the top bit set (2^(32n-1) + 5, and all ones) makes the remainders k * M + t reach the extra word:
    // 2M + (M - 1) is 3 * 2^(32n) - 4 for the all-ones modulus, so word n holds 2. The 3M + t remainder must still be
    // reported, and a following valid remainder corrected.
    // mutant: GpuBigIntDivRemKernels.cu.cs:NWordBarrettMaxCorrections `= 2` -> `= 1` (the k = 2 rows fail)
    // mutant: GpuBigIntDivRemKernels.cu.cs:NWordBarrettMaxCorrections `= 2` -> `= 3` (the k = 3 rows fail)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(33)]
    [InlineData(1024)]
    public void Correct_NormalizedModulus_CorrectsUpToTwoModuliAndReportsThree(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var random = new Random(3400 + words);
        var beta = BigInteger.One << (32 * words);
        foreach (var modulus in new[] { (beta >> 1) + 5, beta - 1 })
        {
            using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));
            using var gpuRemainder = new GpuBigUInt(workspace, words + 1);
            foreach (var residue in new[] { BigInteger.Zero, modulus - 1, RandomBelow(random, modulus) })
            {
                foreach (var moduli in new[] { 0, 1, 2 })
                {
                    Write(workspace, gpuRemainder, residue + moduli * modulus, words + 1);

                    NWordBarrett.Correct(gpuRemainder, gpuModulus);

                    var actual = gpuRemainder.ToBigInteger();
                    Assert.True(
                        residue == actual,
                        $"n {words}, modulus {modulus:X}, k {moduli}, t {residue:X}: corrected to {actual:X}");
                }

                Write(workspace, gpuRemainder, residue + 3 * modulus, words + 1);
                NWordBarrett.Correct(gpuRemainder, gpuModulus);

                var exception = Assert.Throws<InvalidOperationException>(() => gpuRemainder.ToBigInteger());
                Assert.Contains(KernelName, exception.Message);
            }
        }
    }

    // mutant: GpuBigIntDivRemKernels.cu.cs:NWordBarrettMaxCorrections `= 2` -> `= 3` (k = 3 is corrected silently)
    // mutant: NWordBarrett.cs:Correct `workspace.CorrectionStatus?.MarkPending();` -> removed (the launch is not
    // followed by a status copy: nothing else is pending after the warm-up read, so the read does not throw)
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(1)]
    [InlineData(33)]
    [InlineData(1024)]
    public void Correct_RemainderOfThreeModuli_ThrowsAtTheNextReadAndRecovers(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var random = new Random(3100 + words);
        var modulus = RandomWords(random, words);
        var residue = RandomBelow(random, modulus);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));
        using var gpuRemainder = new GpuBigUInt(workspace, ToWords(residue, words + 1));

        // Warm-up: a valid remainder loads the kernel and leaves nothing pending after its read.
        NWordBarrett.Correct(gpuRemainder, gpuModulus);
        Assert.Equal(residue, gpuRemainder.ToBigInteger());

        Write(workspace, gpuRemainder, residue + 3 * modulus, words + 1);
        NWordBarrett.Correct(gpuRemainder, gpuModulus);

        var exception = Assert.Throws<InvalidOperationException>(() => gpuRemainder.ToBigInteger());
        Assert.Contains(KernelName, exception.Message);

        // The failure count only grows and the read reported its increase once: the next read of the same workspace
        // does not throw again, and a valid remainder is corrected.
        Write(workspace, gpuRemainder, residue + 2 * modulus, words + 1);
        NWordBarrett.Correct(gpuRemainder, gpuModulus);
        Assert.Equal(residue, gpuRemainder.ToBigInteger());
    }

    // mutant: GpuBigIntDivRemKernels.cu.cs:NWordBarrettCorrectionKernel the negative check
    // `if ((remainder[remainderWords - 1] & 0x80000000u) != 0)` and its block -> removed (CorrectIntoDivisorRange adds
    // M until the value is in range and reports success: -1 becomes M - 1 and -(2M - 1) becomes 1)
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(33, true)]
    [InlineData(33, false)]
    [InlineData(1024, true)]
    public void Correct_NegativeRemainder_ThrowsAtTheNextRead(int words, bool minusOne)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var random = new Random(3200 + words);
        var modulus = RandomWords(random, words);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));

        // -1 is all ones; -(2M - 1) is the remainder of an estimate that is two moduli too large.
        var negative = minusOne ? BigInteger.MinusOne : -(2 * modulus - 1);
        using var gpuRemainder = new GpuBigUInt(workspace, ToWords(negative, words + 1));

        NWordBarrett.Correct(gpuRemainder, gpuModulus);

        var exception = Assert.Throws<InvalidOperationException>(() => gpuRemainder.ToBigInteger());
        Assert.Contains(KernelName, exception.Message);
    }

    // mutant: NWordBarrett.cs:Correct the remainder.NumWords != modulus.NumWords + 1 guard -> removed
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Correct_RemainderAsWideAsTheModulus_ThrowsArgumentException()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        using var gpuModulus = new GpuBigUInt(workspace, 4);
        using var gpuRemainder = new GpuBigUInt(workspace, 4);

        Assert.Throws<ArgumentException>(() => NWordBarrett.Correct(gpuRemainder, gpuModulus));
    }

    // The replay of a captured launch. The read between the capture and the replay consumes the check that the capture
    // itself requested, so only the replay's own request (LaunchGraph) can make the last read throw.
    // mutant: GSharpKernelProvider.cs:LaunchGraph `GpuCorrectionStatus.Find(stream)?.MarkPending();` -> removed
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(4)]
    [InlineData(33)]
    public void Correct_CapturedInGraphAndReplayed_ReplaysTheCorrectionAndReportsAtTheNextRead(int words)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(8192, GpuExecutionEngine.GSharpAot);
        var random = new Random(3300 + words);
        var modulus = RandomWords(random, words);
        var residue = RandomBelow(random, modulus);
        using var gpuModulus = new GpuBigUInt(workspace, ToWords(modulus, words));
        using var gpuRemainder = new GpuBigUInt(workspace, ToWords(residue, words + 1));

        // Warm-up outside the capture loads the kernel.
        NWordBarrett.Correct(gpuRemainder, gpuModulus);
        Assert.Equal(residue, gpuRemainder.ToBigInteger());

        workspace.Provider.BeginCapture(workspace.Stream);
        NWordBarrett.Correct(gpuRemainder, gpuModulus);
        var graph = workspace.Provider.EndCapture(workspace.Stream);
        var graphExec = workspace.Provider.InstantiateGraph(graph);
        try
        {
            // Nothing ran yet, so this read finds no failure and consumes the capture's request.
            workspace.Provider.SynchronizeStream(workspace.Stream);

            Write(workspace, gpuRemainder, residue + 2 * modulus, words + 1);
            workspace.Provider.LaunchGraph(graphExec, workspace.Stream);
            Assert.Equal(residue, gpuRemainder.ToBigInteger());

            Write(workspace, gpuRemainder, residue + 3 * modulus, words + 1);
            workspace.Provider.LaunchGraph(graphExec, workspace.Stream);
            var exception = Assert.Throws<InvalidOperationException>(() => gpuRemainder.ToBigInteger());
            Assert.Contains(KernelName, exception.Message);
        }
        finally
        {
            workspace.Provider.DestroyGraph(graph, graphExec);
        }
    }

    private static void Write(GpuWorkspace workspace, GpuBigUInt target, BigInteger value, int words) =>
        workspace.Provider.CopyHostToDevice(target.DevicePointer, ToWords(value, words), words, workspace.Stream);

    // Two's complement over the given word count, so a negative value has its top bit set.
    private static uint[] ToWords(BigInteger value, int words)
    {
        var modulus = BigInteger.One << (32 * words);
        var wrapped = ((value % modulus) + modulus) % modulus;
        var result = new uint[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (uint)(wrapped & uint.MaxValue);
            wrapped >>= 32;
        }

        return result;
    }

    // A modulus of exactly the given word count: the top word is not zero.
    private static BigInteger RandomWords(Random random, int words)
    {
        var bytes = new byte[words * 4 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        bytes[words * 4 - 1] |= 0x01;
        return new BigInteger(bytes);
    }

    private static BigInteger RandomBelow(Random random, BigInteger bound)
    {
        var bytes = new byte[bound.GetByteCount(isUnsigned: true) + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        return new BigInteger(bytes) % bound;
    }
}
