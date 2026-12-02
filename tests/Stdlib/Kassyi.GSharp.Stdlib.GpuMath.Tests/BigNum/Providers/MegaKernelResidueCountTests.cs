using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

// Properties checked here (property-test-design §1), for the residue columns of the cooperative mega-kernels:
// - A mega-kernel context that does not ask for exactly two residue columns is refused on the host, before any launch:
//   the kernels read the count from the context, and a context built without it (0) would unpack nothing and transform
//   with a zero modulus, without an error.
// - The host takes the primes, the roots and 1 / M of the columns from Ntt35ConvolutionLauncher.PrimeModulusSpec.All,
//   while the device CRT reads the columns with ModMul1 and ModMul2 (prime 1 and prime 2): the two must agree.
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Stdlib)]
public class MegaKernelResidueCountTests
{
    // The check names the supported count; every other count is refused, 0 (an unset field) first.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/NttWorkspaceBuffers.cs:ThrowIfUnsupportedResidueCount
    //         `residueCount != ResidueCount` -> `residueCount > ResidueCount` (inputs 0, 1 and -1 are accepted)
    // input: 0, 1, 3, -1 (and 2 is accepted)
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(-1)]
    public void ThrowIfUnsupportedResidueCount_NotTwo_Throws(int residueCount)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(residueCount));
        Assert.Contains("ResidueCount = 2", exception.Message);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void ThrowIfUnsupportedResidueCount_Two_Accepts()
    {
        NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(NttWorkspaceBuffers.ResidueCount);
        Assert.Equal(2, NttWorkspaceBuffers.ResidueCount);
    }

    // The three launch paths of the mega-kernels check the context they are given: a default context has
    // Ntt.ResidueCount = 0 and is refused before the shape is recorded and before anything is launched.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:LaunchInverseSqrtMegaKernel
    //         `NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(ctx.Ntt.ResidueCount);` -> removed
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:LaunchReciprocalMegaKernel
    //         `NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(ctx.Ntt.ResidueCount);` -> removed
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/KernelAdvancedMathHandler.cs:LaunchModPowChunks
    //         `NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(ctx.Core.Ntt.ResidueCount);` -> removed
    // input: a default context of each of the three mega-kernels
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public void LaunchMegaKernels_ContextWithoutResidueCount_AreRefused()
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.GSharpAot);

        var sqrtContext = new GpuBigIntSqrtKernels.AotContexts.NewtonRaphson();
        Assert.Throws<InvalidOperationException>(() =>
            CooperativeMegaKernelLauncher.LaunchInverseSqrtMegaKernel(workspace, in sqrtContext, 1u, 256u, 0u));

        var reciprocalContext = new GpuBigIntDivRemKernels.AotContexts.NewtonRaphson();
        Assert.Throws<InvalidOperationException>(() =>
            CooperativeMegaKernelLauncher.LaunchReciprocalMegaKernel(workspace, in reciprocalContext, 1u, 256u, 0u));

        var modPowContext = new GpuBigIntDivRemKernels.AotContexts.ModPowNtt();
        Assert.Throws<InvalidOperationException>(() =>
            KernelAdvancedMathHandler.LaunchModPowChunks(workspace, ref modPowContext, 8, 1u, 256u, 0u));
    }

    // The columns of the mega-kernels are prime 1 and prime 2 of the device (ModMul1 and ModMul2 in the CRT and the
    // pointwise product via PrimeModulusAt), so the host must give the same primes, roots and 1 / M.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/Ntt35ConvolutionLauncher.cs:All
    //         `new(NttPrimeArithmetic.Prime2, NttPrimeArithmetic.NttG2, NttPrimeArithmetic.BarrettMagic2),`
    //         -> `new(NttPrimeArithmetic.Prime3, NttPrimeArithmetic.NttG3, NttPrimeArithmetic.BarrettMagic3),`
    // input: this test (entry 1 is prime 3)
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void PrimeModulusSpecAll_FirstTwoEntries_ArePrime1AndPrime2OfTheDevice()
    {
        var all = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;

        Assert.Equal(
            (NttPrimeArithmetic.Prime1, NttPrimeArithmetic.NttG1, NttPrimeArithmetic.BarrettMagic1),
            (all[0].Prime, all[0].PrimitiveRoot, all[0].BarrettMagic));
        Assert.Equal(
            (NttPrimeArithmetic.Prime2, NttPrimeArithmetic.NttG2, NttPrimeArithmetic.BarrettMagic2),
            (all[1].Prime, all[1].PrimitiveRoot, all[1].BarrettMagic));
    }

    // 1 / M modulo each prime, from the host, is the modular inverse: M * (1 / M) = 1 (mod p), checked with BigInteger.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/Ntt35ConvolutionLauncher.cs:InverseOfLength
    //         `Prime - 2u` -> `Prime - 1u`
    // input: M = 2, 512, 131072, 2^25 (the longest transform) on prime 1 and prime 2
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(512)]
    [InlineData(131072)]
    [InlineData(1 << 25)]
    public void PrimeModulusSpecInverseOfLength_FirstTwoPrimes_IsTheModularInverse(int length)
    {
        var all = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;

        for (var column = 0; column < 2; column++)
        {
            var prime = all[column].Prime;
            var inverse = all[column].InverseOfLength(length);
            Assert.Equal(BigInteger.One, new BigInteger(length) * inverse % prime);
        }
    }
}
