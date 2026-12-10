#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A <c>fixed</c> local lives to the end of its statement (C# scope), so a barrier after the statement does not carry
/// the pinned pointer across it. Every path runs each kernel and gives the value the C# definition gives.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class FixedScopeDifferentialTests
{
    private delegate void FixedScopeLaunch(int[] data, int[] other, uint[] result, uint gridDimX, uint blockDimX);

    private static int Data(int i) => (i * 7 + 3) % 11;

    private static int Other(int i) => (i * 5 + 1) % 13;

    private static void RunOnEveryPath(FixedScopeLaunch launch, int gridDimX, int blockDimX, Func<int, uint> expectedOf)
    {
        var count = gridDimX * blockDimX;
        var data = Enumerable.Range(0, count).Select(Data).ToArray();
        var other = Enumerable.Range(0, count).Select(Other).ToArray();
        var expected = Enumerable.Range(0, count).Select(expectedOf).ToArray();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var result = new uint[count];
            path.Run(() => launch(data, other, result, (uint)gridDimX, (uint)blockDimX));
            Assert.True(expected.SequenceEqual(result),
                $"{path.Name} {gridDimX}x{blockDimX}: expected [{string.Join(",", expected.Select(v => v.ToString("X")))}], "
                + $"got [{string.Join(",", result.Select(v => v.ToString("X")))}]");
        }
    }

    // The pinned local of the statement stays a local: the barrier after it does not move it into the frame
    [SkippableTheory]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(1, 32)]
    [InlineData(2, 40)]
    [Scenario(TestScenario.HappyPath)]
    public void FixedThenBarrier_PinnedArrayIsRead_ThenAddsAfterTheBarrier(int gridDimX, int blockDimX) =>
        RunOnEveryPath(
            static (d, o, r, g, b) => FixedScopeDifferentialKernels.LaunchFixedThenBarrierKernel(
                d, o, r, gridDimX: g, blockDimX: b),
            gridDimX,
            blockDimX,
            static i => (uint)Data(i) + 0x100u);

    // Three rounds of r = r * 3 + p[g]
    [SkippableTheory]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(1, 32)]
    [InlineData(2, 40)]
    [Scenario(TestScenario.HappyPath)]
    public void FixedThenBarrierInLoop_EveryIteration_PinsAgainAndReadsTheArray(int gridDimX, int blockDimX) =>
        RunOnEveryPath(
            static (d, o, r, g, b) => FixedScopeDifferentialKernels.LaunchFixedThenBarrierInLoopKernel(
                d, o, r, gridDimX: g, blockDimX: b),
            gridDimX,
            blockDimX,
            static i => (uint)Data(i) * 13u);

    [SkippableTheory]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(1, 32)]
    [InlineData(2, 40)]
    [Scenario(TestScenario.Boundary)]
    public void FixedTwoDeclaratorsThenBarrier_BothPinnedArraysAreRead(int gridDimX, int blockDimX) =>
        RunOnEveryPath(
            static (d, o, r, g, b) => FixedScopeDifferentialKernels.LaunchFixedTwoDeclaratorsThenBarrierKernel(
                d, o, r, gridDimX: g, blockDimX: b),
            gridDimX,
            blockDimX,
            static i => (uint)(Data(i) * 16 + Other(i)) + 0x1000u);

    [SkippableTheory]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(1, 32)]
    [InlineData(2, 40)]
    [Scenario(TestScenario.Boundary)]
    public void FixedInNestedBlockThenBarrier_PinnedArrayIsRead(int gridDimX, int blockDimX) =>
        RunOnEveryPath(
            static (d, o, r, g, b) => FixedScopeDifferentialKernels.LaunchFixedInNestedBlockThenBarrierKernel(
                d, o, r, gridDimX: g, blockDimX: b),
            gridDimX,
            blockDimX,
            static i => (uint)Data(i) + 0x10100u);

    // The second fixed statement names its own p, not the one of the first
    [SkippableTheory]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(1, 32)]
    [InlineData(2, 40)]
    [Scenario(TestScenario.Boundary)]
    public void FixedSameNameAfterBarrier_SecondStatementReadsItsOwnArray(int gridDimX, int blockDimX) =>
        RunOnEveryPath(
            static (d, o, r, g, b) => FixedScopeDifferentialKernels.LaunchFixedSameNameAfterBarrierKernel(
                d, o, r, gridDimX: g, blockDimX: b),
            gridDimX,
            blockDimX,
            static i => (uint)Data(i) * 16u + (uint)Other(i));

    // The order that already worked: the barrier first, the fixed statement after it
    [SkippableTheory]
    [InlineData(1, 1)]
    [InlineData(1, 8)]
    [InlineData(1, 32)]
    [InlineData(2, 40)]
    [Scenario(TestScenario.HappyPath)]
    public void BarrierThenFixed_PinnedArrayIsRead(int gridDimX, int blockDimX) =>
        RunOnEveryPath(
            static (d, o, r, g, b) => FixedScopeDifferentialKernels.LaunchBarrierThenFixedKernel(
                d, o, r, gridDimX: g, blockDimX: b),
            gridDimX,
            blockDimX,
            static i => 3u + (uint)Data(i));
}
