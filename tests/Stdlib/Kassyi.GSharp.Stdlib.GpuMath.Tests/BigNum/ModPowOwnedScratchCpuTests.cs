#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The zero-sync ModPow ladder in CPU fallback mode: no NTT scratch is allocated, because no NTT kernel is launched.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class ModPowOwnedScratchCpuTests
{
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void LadderBuffers_CpuFallback_AllocatesNoNttScratch()
    {
        const int Words = 40;
        using var fallback = CpuFallbackScope.Enter();
        using var workspace = new GpuWorkspace(4096);
        using var modulus = GpuBigUInt.FromBigInteger(workspace, (BigInteger.One << (Words * 32 - 1)) + 1, Words);
        var before = workspace.GetMemoryStatistics().LiveBuffers;

        // The three arguments are taken over by the ladder; it allocates the product, quotient and remainder, and no
        // scratch.
        // mutant: ModPowZeroSyncController.cs:LadderBuffers `if (!GpuKernelLoader.IsCpuFallbackMode)` -> `if (true)`
        // (the scratch is allocated on the host)
        using (var buffers = new ModPowZeroSyncController.LadderBuffers(
                   new GpuBigUInt(workspace, 2 * Words),
                   new GpuBigUInt(workspace, 2 * Words),
                   modulus,
                   new GpuBigUInt(workspace, 4 * Words),
                   targetBits: 0,
                   aActualWords: 4 * Words,
                   numWords: Words))
        {
            Assert.Null(buffers.ProductScratch);
            Assert.Equal(before + 6, workspace.GetMemoryStatistics().LiveBuffers);
        }

        Assert.Equal(before, workspace.GetMemoryStatistics().LiveBuffers);
    }
}
