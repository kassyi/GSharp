#nullable enable

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>Tests of the sizes of <see cref="PietrzakSchedule"/>: witnesses, storage slots and workspace slots.</summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class PietrzakScheduleTests
{
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(2, 1, 2, 7)]
    [InlineData(31, 2, 5, 4 * 2 + 6)]
    [InlineData(100, 6, 17, 2 * 64 + 3 * 32)]
    [InlineData(1000, 10, 29, 2 * 1024 + 3 * 512)]
    public void Sizes_ForTheDepthOfTheTree_FollowTheFormat(int e, int proofPower, int witnessCount, int storageSlots)
    {
        // Round 0 sends two witnesses and each of the other k - 1 rounds three; the leaves take 2n slots and the three
        // folded copies of n / 2 residues follow them (n = 2^k).
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakSchedule.cs:WitnessCount `2 + Repetitions * (ProofPower - 1)` -> `Repetitions * ProofPower`
        // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Algorithms/PietrzakSchedule.cs:TotalStorageSlots `Repetitions * (SegmentLeafCount / 2)` -> `Repetitions * (SegmentLeafCount / 2 - 1)`
        var schedule = new PietrzakSchedule(new FermatPrpProofHeader(e, 3, proofPower));

        Assert.Equal(witnessCount, schedule.WitnessCount);
        Assert.Equal(storageSlots, schedule.TotalStorageSlots);
        Assert.Equal(2 * (1 << proofPower), schedule.TotalLeafSlots);
        Assert.Equal(schedule.TotalLeafSlots, schedule.GetWorkSlot(0, 0));
        Assert.Equal(schedule.TotalStorageSlots - 1, schedule.GetWorkSlot(PietrzakSchedule.Repetitions - 1, (1 << proofPower) / 2 - 1));
    }
}
