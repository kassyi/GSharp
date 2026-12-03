using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Kassyi.GSharp.Runtime.Interop;
using Kassyi.GSharp.Stdlib.GpuMath;
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Henicos.Benchmarks;

/// <summary>
/// Times the cooperative mega-kernel NTT operations (<c>InverseSqrt</c>, <c>Reciprocal</c>, <c>ModPow</c>) and
/// standalone 3-prime 35-bit NTT multiplication and squaring across transform lengths <c>2^10</c> through <c>2^24</c>
/// (<c>arithmetic ntt-product</c>, Part of #2132).
/// </summary>
/// <remarks>
/// <para>
/// Each <c>(Kernel, Log2Points = k)</c> pair chooses the largest operand word count <c>n</c> whose baseline transform
/// length is <c>2^k</c> (clamped at <c>2^23</c> words for standalone <c>Multiply</c> and <c>Square</c> at <c>k = 24</c>
/// because <see cref="Ntt35ConvolutionLauncher.TransformLengthFor35"/> caps products at <c>2^24</c> words). The
/// baseline is the length of 16-bit digits over two primes, so the widths do not move when the inverse square root and
/// the reciprocal run 32-bit digits over three primes, whose live transform is <c>2^(k - 1)</c> points.
/// </para>
/// <para>
/// <see cref="NttProductKernel.ModPow"/> is measured for <c>k = 10..16</c> with a 2-word exponent and
/// <see cref="GpuWorkspace.PolyAlgorithmThreshold"/> set to <c>32 * n</c> so every case takes the cooperative
/// mega-kernel path. Each <c>ModPow</c> row also runs one Barrett reciprocal at <c>targetBits = 96 * n + 512</c>
/// (product length <c>7 * n + 32</c>, transform length <c>2^k</c> of 32-bit digits over three primes — e.g. 1024
/// points at <c>k = 10</c> and 65536 at <c>k = 16</c>; <c>2^(k + 1)</c> before the move to 32-bit digits) before the
/// ladder.
/// </para>
/// </remarks>
[Config(typeof(NttProductBenchmarkConfig))]
public class GpuBigIntNttProductBenchmark : IDisposable
{
    private sealed class NttProductBenchmarkConfig : ManualConfig
    {
        public NttProductBenchmarkConfig() =>
            AddJob(Job.Default
                .WithToolchain(InProcessEmitToolchain.Instance)
                .WithWarmupCount(2)
                .WithIterationCount(5)
                .AsDefault());
    }

    private GpuKernelLoader.CudaContextScope? _scope;
    private GpuWorkspace? _workspace;
    private GpuBigUInt? _operandA;
    private GpuBigUInt? _operandB;
    private GpuBigUInt? _exponent;
    private GpuBigUInt? _modulus;
    private GpuBigUInt? _result;
    private Action? _run;

    /// <summary>One valid <c>(Kernel, Log2Points)</c> benchmark case.</summary>
    /// <param name="Kernel">The NTT-backed operation to time.</param>
    /// <param name="Log2Points">Base-2 logarithm <c>k</c> of the baseline NTT transform length <c>2^k</c>.</param>
    public readonly record struct Case(NttProductKernel Kernel, int Log2Points)
    {
        /// <inheritdoc/>
        public override string ToString() => $"{Kernel} k={Log2Points}";
    }

    /// <summary>Gets or sets the measured kernel and log2 transform length.</summary>
    [ParamsSource(nameof(Cases))]
    public Case Target { get; set; }

    /// <summary>
    /// Gets every valid <c>(Kernel, Log2Points)</c> combination: <c>k = 10..24</c> for
    /// <see cref="NttProductKernel.InverseSqrt"/>, <see cref="NttProductKernel.Reciprocal"/>,
    /// <see cref="NttProductKernel.Multiply"/>, and <see cref="NttProductKernel.Square"/>;
    /// <c>k = 10..16</c> for <see cref="NttProductKernel.ModPow"/>.
    /// </summary>
    public static IEnumerable<Case> Cases()
    {
        for (var k = NttProductBenchmarkSizes.MinLog2Points; k <= NttProductBenchmarkSizes.MaxLog2Points; k++)
        {
            yield return new Case(NttProductKernel.InverseSqrt, k);
        }

        for (var k = NttProductBenchmarkSizes.MinLog2Points; k <= NttProductBenchmarkSizes.MaxLog2Points; k++)
        {
            yield return new Case(NttProductKernel.Reciprocal, k);
        }

        for (var k = NttProductBenchmarkSizes.MinLog2Points; k <= NttProductBenchmarkSizes.MaxModPowLog2Points; k++)
        {
            yield return new Case(NttProductKernel.ModPow, k);
        }

        for (var k = NttProductBenchmarkSizes.MinLog2Points; k <= NttProductBenchmarkSizes.MaxLog2Points; k++)
        {
            yield return new Case(NttProductKernel.Multiply, k);
        }

        for (var k = NttProductBenchmarkSizes.MinLog2Points; k <= NttProductBenchmarkSizes.MaxLog2Points; k++)
        {
            yield return new Case(NttProductKernel.Square, k);
        }
    }

    [GlobalSetup]
    public void Setup()
    {
        try
        {
            _scope = new GpuKernelLoader.CudaContextScope();
            var n = NttProductBenchmarkSizes.OperandWordsFor(Target.Kernel, Target.Log2Points);
            var workspace = new GpuWorkspace(
                Math.Max(4096, NttProductBenchmarkSizes.WorkspaceWordsFor(Target.Kernel, n)));
            _workspace = workspace;
            _run = PrepareOperation(workspace, new Random(2132), Target.Kernel, n);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Dispose();
            throw;
        }
    }

    [GlobalCleanup]
    public void Cleanup() => Dispose();

    /// <summary>Runs the selected NTT-backed operation once and synchronizes the CUDA stream.</summary>
    [Benchmark]
    public void Run()
    {
        var workspace = _workspace ?? throw new InvalidOperationException("The benchmark is not set up.");
        var run = _run ?? throw new InvalidOperationException("The benchmark is not set up.");
        run();
        workspace.Provider.SynchronizeStream(workspace.Stream);
    }

    public void Dispose()
    {
        _run = null;
        _result?.Dispose();
        _modulus?.Dispose();
        _exponent?.Dispose();
        _operandB?.Dispose();
        _operandA?.Dispose();
        _workspace?.Dispose();
        _scope?.Dispose();
        _result = null;
        _modulus = null;
        _exponent = null;
        _operandB = null;
        _operandA = null;
        _workspace = null;
        _scope = null;
        GC.SuppressFinalize(this);
    }

    private Action PrepareOperation(GpuWorkspace workspace, Random random, NttProductKernel kernel, int n) =>
        kernel switch
        {
            NttProductKernel.InverseSqrt => CreateInverseSqrtOperation(workspace, random, n),
            NttProductKernel.Reciprocal => CreateReciprocalOperation(workspace, random, n),
            NttProductKernel.ModPow => CreateModPowOperation(workspace, random, n),
            NttProductKernel.Multiply => CreateMultiplyOperation(workspace, random, n),
            NttProductKernel.Square => CreateSquareOperation(workspace, random, n),
            _ => throw new ArgumentOutOfRangeException(nameof(kernel), kernel, "Unknown NTT product kernel.")
        };

    private Action CreateInverseSqrtOperation(GpuWorkspace workspace, Random random, int n)
    {
        var operandA = new GpuBigUInt(workspace, RandomWords(random, n, setTopBit: true));
        var result = new GpuBigUInt(workspace, n + NttProductBenchmarkSizes.InverseSqrtMarginWords);
        _operandA = operandA;
        _result = result;
        return () => GpuBigIntDivRem.InverseSqrt(
            operandA, result, marginWords: NttProductBenchmarkSizes.InverseSqrtMarginWords);
    }

    private Action CreateReciprocalOperation(GpuWorkspace workspace, Random random, int n)
    {
        var targetBits = NttProductBenchmarkSizes.ReciprocalTargetBits(n);
        var operandA = new GpuBigUInt(workspace, RandomWords(random, n, setTopBit: true));
        var result = new GpuBigUInt(workspace, targetBits / 32 + 1);
        _operandA = operandA;
        _result = result;
        return () => GpuBigIntDivRem.Reciprocal(operandA, result, targetBits: targetBits);
    }

    private Action CreateModPowOperation(GpuWorkspace workspace, Random random, int n)
    {
        workspace.PolyAlgorithmThreshold = 32 * n;
        var modWords = RandomWords(random, n, setTopBit: true);
        modWords[0] |= 1u;
        var baseWords = RandomWords(random, n, setTopBit: false);
        baseWords[^1] &= 0x7FFF_FFFFu;
        var expWords = RandomWords(random, NttProductBenchmarkSizes.ModPowExponentWords, setTopBit: true);
        var operandA = new GpuBigUInt(workspace, baseWords);
        var exponent = new GpuBigUInt(workspace, expWords);
        var modulus = new GpuBigUInt(workspace, modWords);
        var result = new GpuBigUInt(workspace, n);
        _operandA = operandA;
        _exponent = exponent;
        _modulus = modulus;
        _result = result;
        return () => GpuBigIntDivRem.ModPow(operandA, exponent, modulus, result);
    }

    private Action CreateMultiplyOperation(GpuWorkspace workspace, Random random, int n)
    {
        var operandA = new GpuBigUInt(workspace, RandomWords(random, n, setTopBit: true));
        var operandB = new GpuBigUInt(workspace, RandomWords(random, n, setTopBit: true));
        var result = new GpuBigUInt(workspace, 2 * n);
        _operandA = operandA;
        _operandB = operandB;
        _result = result;
        return () => GpuBigIntMath.Mul(operandA, operandB, result);
    }

    private Action CreateSquareOperation(GpuWorkspace workspace, Random random, int n)
    {
        var operandA = new GpuBigUInt(workspace, RandomWords(random, n, setTopBit: true));
        var result = new GpuBigUInt(workspace, 2 * n);
        _operandA = operandA;
        _result = result;
        return () => GpuBigIntMath.Mul(operandA, operandA, result);
    }

    private static uint[] RandomWords(Random random, int count, bool setTopBit)
    {
        var words = new uint[count];
        for (var i = 0; i < count; i++)
        {
            words[i] = (uint)random.NextInt64(0, 1L << 32);
        }

        if (setTopBit)
        {
            words[^1] |= 0x8000_0000u;
        }

        return words;
    }
}
