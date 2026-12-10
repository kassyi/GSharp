#nullable enable
namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// ModPow in CPU fallback mode above the polynomial threshold: the host computes the power, so the n-word Barrett
/// ladder (its buffers, constants and NTT scratches) is never allocated.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class ModPowOwnedScratchCpuTests
{
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ModPow_CpuFallbackAboveThreshold_AllocatesNoLadder()
    {
        // 40 words = 1280 bits, above the 1024-bit polynomial threshold, so on the GPU this width takes the ladder.
        const int Words = 40;
        using var fallback = CpuFallbackScope.Enter();
        using var workspace = new GpuWorkspace(4096);
        var modValue = (BigInteger.One << (Words * 32 - 1)) + 12345;
        var baseValue = (BigInteger.One << (Words * 32 - 3)) + 987654321;
        var exponent = (BigInteger.One << 61) + 3;
        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, baseValue, Words);
        using var gpuExponent = GpuBigUInt.FromBigInteger(workspace, exponent, 2);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modValue, Words);
        using var result = new GpuBigUInt(workspace, Words);
        Assert.True(Words * 32 > workspace.PolyAlgorithmThreshold);
        var before = workspace.GetMemoryStatistics();

        // mutant: GpuBigIntDivRem.ModPow.cs:ModPowCore `if (GpuKernelLoader.IsCpuFallbackMode)` -> `if (false)`
        // (the ladder allocates its buffers on the host)
        GpuBigIntDivRem.ModPow(gpuBase, gpuExponent, gpuMod, result);

        Assert.Equal(BigInteger.ModPow(baseValue, exponent, modValue), result.ToBigInteger());
        var after = workspace.GetMemoryStatistics();
        Assert.Equal(before.PeakLiveBuffers, after.PeakLiveBuffers);
        Assert.Equal(before.LiveBuffers, after.LiveBuffers);
    }
}
