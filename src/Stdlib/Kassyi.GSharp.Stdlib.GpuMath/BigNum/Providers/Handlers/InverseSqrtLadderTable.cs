using Kassyi.GSharp.Stdlib.GpuMath.BigNum.Kernels;

namespace Kassyi.GSharp.Stdlib.GpuMath.BigNum.Providers.Handlers;

/// <summary>
/// Writes the level table that <see cref="GpuBigIntSqrtKernels.InverseSqrtLadderMegaKernel"/> reads: a header and one
/// row per level of an <see cref="InverseSqrtLadderSchedule"/>, with the inverse lengths that the schedule does not
/// carry.
/// </summary>
internal static class InverseSqrtLadderTable
{
    /// <summary>
    /// The words of the table of <paramref name="levelCount"/> levels.
    /// </summary>
    public static int WordCount(int levelCount) =>
        GpuBigIntSqrtKernels.LadderHeaderWords + levelCount * GpuBigIntSqrtKernels.LadderLevelWords;

    /// <summary>
    /// Builds the table: header words <see cref="GpuBigIntSqrtKernels.LadderLevelCountWord"/>,
    /// <see cref="GpuBigIntSqrtKernels.LadderOutShiftWord"/> and <see cref="GpuBigIntSqrtKernels.LadderFlagsWord"/>,
    /// then per level <c>P, Q, Dw, AWords, AFirstWord, SFirstWord, Length, TwiddleShift, InverseLength1..3, OneBit,
    /// DShiftBits, DyShiftBits</c> and two spare words.
    /// </summary>
    /// <param name="schedule">The levels.</param>
    /// <param name="tableLength">The length of the twiddle table that every level reads.</param>
    /// <param name="checksResidual">Whether the kernel checks the residual of every level.</param>
    /// <exception cref="InvalidOperationException">The twiddle shift that <see cref="NttLevelLengths"/> computes for a
    /// level is not the one of its row: the table of the launch is not the one the schedule was built for.</exception>
    public static uint[] Create(InverseSqrtLadderSchedule schedule, int tableLength, bool checksResidual)
    {
        var table = new uint[WordCount(schedule.LevelCount)];
        table[GpuBigIntSqrtKernels.LadderLevelCountWord] = (uint)schedule.LevelCount;
        table[GpuBigIntSqrtKernels.LadderOutShiftWord] = (uint)schedule.OutShift;
        table[GpuBigIntSqrtKernels.LadderFlagsWord] =
            checksResidual ? GpuBigIntSqrtKernels.LadderCheckResidualFlag : 0u;

        var levels = schedule.Levels;
        for (var i = 0; i < levels.Length; i++)
        {
            var row = levels[i];
            var length = NttLevelLengths.Create(tableLength, row.Length);
            if (length.TwiddleShift != row.TwiddleShift)
            {
                throw new InvalidOperationException(
                    $"Level {i} of the ladder has a twiddle shift of {row.TwiddleShift}, but a table of " +
                    $"{tableLength} points gives {length.TwiddleShift} for its length of {row.Length}.");
            }

            var offset = GpuBigIntSqrtKernels.LadderHeaderWords + i * GpuBigIntSqrtKernels.LadderLevelWords;
            table[offset] = (uint)row.P;
            table[offset + 1] = (uint)row.Q;
            table[offset + 2] = (uint)row.Dw;
            table[offset + 3] = (uint)row.AWords;
            table[offset + 4] = (uint)row.AFirstWord;
            table[offset + 5] = (uint)row.SFirstWord;
            table[offset + 6] = (uint)row.Length;
            table[offset + 7] = (uint)row.TwiddleShift;
            table[offset + 8] = length.InverseLength1;
            table[offset + 9] = length.InverseLength2;
            table[offset + 10] = length.InverseLength3;
            table[offset + 11] = (uint)row.OneBit;
            table[offset + 12] = (uint)row.DShiftBits;
            table[offset + 13] = (uint)row.DyShiftBits;
        }

        return table;
    }
}
