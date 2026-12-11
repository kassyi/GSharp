#nullable enable
using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.GSharp.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The level table that the ladder kernel reads: the header, the 16 words of each level and the inverse lengths that
/// the schedule does not carry.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Stdlib)]
public class InverseSqrtLadderTableTests
{
    // Each level is the 14 fields of its row at the offsets the kernel reads, after a header of the level count, the
    // shift of the result and the flags; the inverse lengths are those of its own length over the table of the launch.
    // mutant: src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath/BigNum/Providers/Handlers/InverseSqrtLadderTable.cs:Create
    //         `table[offset + 4] = (uint)row.AFirstWord;` -> `table[offset + 5] = (uint)row.AFirstWord;` (and the same
    //         for any pair of fields)
    // input: h = 1100, m = 550 (12 levels, the table of the last level)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_ListedShape_PutsEveryFieldAtItsOffset()
    {
        var schedule = InverseSqrtLadderSchedule.Build(1100, 550);
        var tableLength = schedule.Levels[^1].Length;

        var table = InverseSqrtLadderTable.Create(schedule, tableLength, checksResidual: true);

        Assert.Equal(InverseSqrtLadderTable.WordCount(schedule.LevelCount), table.Length);
        Assert.Equal((uint)schedule.LevelCount, table[GpuBigIntSqrtKernels.LadderLevelCountWord]);
        Assert.Equal((uint)schedule.OutShift, table[GpuBigIntSqrtKernels.LadderOutShiftWord]);
        Assert.Equal(GpuBigIntSqrtKernels.LadderCheckResidualFlag, table[GpuBigIntSqrtKernels.LadderFlagsWord]);
        for (var i = 0; i < schedule.LevelCount; i++)
        {
            var row = schedule.Levels[i];
            var length = NttLevelLengths.Create(tableLength, row.Length);
            var at = GpuBigIntSqrtKernels.LadderHeaderWords + i * GpuBigIntSqrtKernels.LadderLevelWords;
            uint[] expected =
            [
                (uint)row.P, (uint)row.Q, (uint)row.Dw, (uint)row.AWords, (uint)row.AFirstWord,
                (uint)row.SFirstWord, (uint)row.Length, (uint)row.TwiddleShift, length.InverseLength1,
                length.InverseLength2, length.InverseLength3, (uint)row.OneBit, (uint)row.DShiftBits,
                (uint)row.DyShiftBits, 0u, 0u
            ];
            Assert.Equal(expected, table.AsSpan(at, GpuBigIntSqrtKernels.LadderLevelWords).ToArray());
        }
    }

    // The flag word is zero when the check is off.
    // mutant: InverseSqrtLadderTable.cs:Create `checksResidual ? LadderCheckResidualFlag : 0u` ->
    //         `LadderCheckResidualFlag`
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Create_CheckOff_LeavesTheFlagsClear()
    {
        var schedule = InverseSqrtLadderSchedule.Build(40, 20);

        var table = InverseSqrtLadderTable.Create(schedule, schedule.Levels[^1].Length, checksResidual: false);

        Assert.Equal(0u, table[GpuBigIntSqrtKernels.LadderFlagsWord]);
    }

    // The twiddle shift of a row is relative to the table of the last level; a table of another length is refused.
    // mutant: InverseSqrtLadderTable.cs:Create the comparison `length.TwiddleShift != row.TwiddleShift` removed
    // input: h = 1100, m = 550 with a table twice as long as the last level
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Create_TableOfAnotherLength_Throws()
    {
        var schedule = InverseSqrtLadderSchedule.Build(1100, 550);

        Assert.Throws<InvalidOperationException>(() =>
            InverseSqrtLadderTable.Create(schedule, 2 * schedule.Levels[^1].Length, checksResidual: false));
    }
}
