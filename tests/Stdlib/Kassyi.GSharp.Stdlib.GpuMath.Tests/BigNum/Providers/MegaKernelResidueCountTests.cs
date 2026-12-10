using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Providers;

// Properties checked here (property-test-design §1), for the residue columns of the cooperative mega-kernels:
// - A mega-kernel context that does not ask for exactly the residue columns of its kernel (three for the inverse square
//   root and the reciprocal, two for the modular exponentiation) is refused on the host, before any launch: the kernels
//   read the count from the context, and a context built without it (0) would unpack nothing and transform with a zero
//   modulus, without an error; a context of the other kernel's count would read buffers of another layout.
// - The host takes the primes, the roots and 1 / M of the columns from Ntt35ConvolutionLauncher.PrimeModulusSpec.All,
//   while the device CRT reads the columns with ModMul1, ModMul2 and ModMul3 (prime 1, prime 2 and prime 3): the three
//   must agree.
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Stdlib)]
public class MegaKernelResidueCountTests
{
    // The check names the supported count of the kernel; every other count is refused, 0 (an unset field) first, and
    // the count of the other kernel too.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/NttWorkspaceBuffers.cs:ThrowIfUnsupportedResidueCount
    //         `residueCount != expectedResidueCount` -> `residueCount > expectedResidueCount` (inputs 0, 1 and -1 are accepted)
    // input: expected 2 with 0, 1, 3, -1 and expected 3 with 0, 1, 2, 4, -1 (the matching count is accepted below)
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    [InlineData(2, -1)]
    [InlineData(3, 0)]
    [InlineData(3, 1)]
    [InlineData(3, 2)]
    [InlineData(3, 4)]
    [InlineData(3, -1)]
    public void ThrowIfUnsupportedResidueCount_NotTheCountOfTheKernel_Throws(int expectedResidueCount, int residueCount)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(residueCount, expectedResidueCount));
        Assert.Contains($"ResidueCount = {expectedResidueCount}", exception.Message);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(NttWorkspaceBuffers.MegaKernelResidueCount16)]
    [InlineData(NttWorkspaceBuffers.MegaKernelResidueCount32)]
    public void ThrowIfUnsupportedResidueCount_TheCountOfTheKernel_Accepts(int residueCount)
    {
        Assert.Null(Record.Exception(
            () => NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(residueCount, residueCount)));
    }

    // The two counts are the number of primes of the products of 16-bit and of 32-bit digits.
    // (Setting MegaKernelResidueCount32 to 2 does not compile: the two counts are the labels of one switch.)
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void MegaKernelResidueCounts_AreTwoPrimesOf16BitDigitsAndThreeOf32BitDigits()
    {
        Assert.Equal(2, NttWorkspaceBuffers.MegaKernelResidueCount16);
        Assert.Equal(3, NttWorkspaceBuffers.MegaKernelResidueCount32);
    }

    // The three launch paths of the mega-kernels check the context they are given: a default context has
    // Ntt.ResidueCount = 0 and is refused before the shape is recorded and before anything is launched, and so is a
    // context that asks for the other kernel's count (two for the inverse square root and the reciprocal, three for the
    // modular exponentiation).
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:LaunchInverseSqrtMegaKernel
    //         `NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(... NttWorkspaceBuffers.MegaKernelResidueCount32);` -> removed
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:LaunchInverseSqrtMegaKernel
    //         `ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32` -> `ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount16`
    //         (the context of two columns is accepted)
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:LaunchReciprocalMegaKernel
    //         `NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(... NttWorkspaceBuffers.MegaKernelResidueCount32);` -> removed
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/CooperativeMegaKernelLauncher.cs:LaunchReciprocalMegaKernel
    //         `ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32` -> `ctx.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount16`
    //         (the context of two columns is accepted)
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/KernelAdvancedMathHandler.cs:LaunchModPowChunks
    //         `NttWorkspaceBuffers.ThrowIfUnsupportedResidueCount(... NttWorkspaceBuffers.MegaKernelResidueCount16);` -> removed
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/KernelAdvancedMathHandler.cs:LaunchModPowChunks
    //         `ctx.Core.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount16` -> `ctx.Core.Ntt.ResidueCount, NttWorkspaceBuffers.MegaKernelResidueCount32`
    //         (the context of three columns is accepted)
    // input: a default context of each of the three mega-kernels, and a context of the other kernel's count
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
        sqrtContext.Ntt.ResidueCount = NttWorkspaceBuffers.MegaKernelResidueCount16;
        Assert.Throws<InvalidOperationException>(() =>
            CooperativeMegaKernelLauncher.LaunchInverseSqrtMegaKernel(workspace, in sqrtContext, 1u, 256u, 0u));

        var reciprocalContext = new GpuBigIntDivRemKernels.AotContexts.NewtonRaphson();
        Assert.Throws<InvalidOperationException>(() =>
            CooperativeMegaKernelLauncher.LaunchReciprocalMegaKernel(workspace, in reciprocalContext, 1u, 256u, 0u));
        reciprocalContext.Ntt.ResidueCount = NttWorkspaceBuffers.MegaKernelResidueCount16;
        Assert.Throws<InvalidOperationException>(() =>
            CooperativeMegaKernelLauncher.LaunchReciprocalMegaKernel(workspace, in reciprocalContext, 1u, 256u, 0u));

        var modPowContext = new GpuBigIntDivRemKernels.AotContexts.ModPowNtt();
        // The refusal comes before the first launch, whatever the exponent.
        var plan = ModPowExponentPlan.Create(new uint[8]);
        Assert.Throws<InvalidOperationException>(() =>
            KernelAdvancedMathHandler.LaunchModPowChunks(workspace, ref modPowContext, in plan, 1u, 256u, 0u));
        modPowContext.Core.Ntt.ResidueCount = NttWorkspaceBuffers.MegaKernelResidueCount32;
        Assert.Throws<InvalidOperationException>(() =>
            KernelAdvancedMathHandler.LaunchModPowChunks(workspace, ref modPowContext, in plan, 1u, 256u, 0u));
    }

    // The columns of the mega-kernels are prime 1, prime 2 and prime 3 of the device (ModMul1, ModMul2 and ModMul3 in
    // the CRT and the pointwise product via PrimeModulusAt), so the host must give the same primes, roots and 1 / M.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/Ntt35ConvolutionLauncher.cs:All
    //         `new(NttPrimeArithmetic.Prime2, NttPrimeArithmetic.NttG2, NttPrimeArithmetic.BarrettMagic2),`
    //         -> `new(NttPrimeArithmetic.Prime3, NttPrimeArithmetic.NttG3, NttPrimeArithmetic.BarrettMagic3),`
    // input: this test (entry 1 is prime 3)
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void PrimeModulusSpecAll_Entries_ArePrime1Prime2AndPrime3OfTheDevice()
    {
        var all = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        Assert.Equal(3, all.Length);

        Assert.Equal(
            (NttPrimeArithmetic.Prime1, NttPrimeArithmetic.NttG1, NttPrimeArithmetic.BarrettMagic1),
            (all[0].Prime, all[0].PrimitiveRoot, all[0].BarrettMagic));
        Assert.Equal(
            (NttPrimeArithmetic.Prime2, NttPrimeArithmetic.NttG2, NttPrimeArithmetic.BarrettMagic2),
            (all[1].Prime, all[1].PrimitiveRoot, all[1].BarrettMagic));
        Assert.Equal(
            (NttPrimeArithmetic.Prime3, NttPrimeArithmetic.NttG3, NttPrimeArithmetic.BarrettMagic3),
            (all[2].Prime, all[2].PrimitiveRoot, all[2].BarrettMagic));
    }

    // 1 / M modulo each prime, from the host, is the modular inverse: M * (1 / M) = 1 (mod p), checked with BigInteger.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/Ntt35ConvolutionLauncher.cs:InverseOfLength
    //         `Prime - 2u` -> `Prime - 1u`
    // input: M = 2, 512, 131072, 2^25 (the longest transform) on prime 1, prime 2 and prime 3
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2)]
    [InlineData(512)]
    [InlineData(131072)]
    [InlineData(1 << 25)]
    public void PrimeModulusSpecInverseOfLength_EveryPrime_IsTheModularInverse(int length)
    {
        var all = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;

        for (var column = 0; column < 3; column++)
        {
            var prime = all[column].Prime;
            var inverse = all[column].InverseOfLength(length);
            Assert.Equal(BigInteger.One, new BigInteger(length) * inverse % prime);
        }
    }
}
