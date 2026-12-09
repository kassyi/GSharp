#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.GSharp.Runtime.Aot;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// <c>Warp.ActiveMask()</c> returns the lanes that reach the call together (#844): the lanes that took the same way
/// through the thread-dependent branches since the warp last ran together, and have not exited. The expected values are
/// the ones the GPU gives (RTX 3070 Ti, sm_86, CUDA 13.4); CUDA documents only that the result holds the caller and no
/// lane that has exited, and from Volta on it may hold fewer lanes, so the CPU paths return the classic SIMT value.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class WarpActiveMaskDifferentialTests
{
    // Runs the launch on every path of this build and compares the output with the expected values
    private static void RunOnEveryPath<T>(int outputLength, Action<T[]> launch, T[] expected,
        IReadOnlyList<DiffPathRunner>? paths = null)
    {
        foreach (var path in paths ?? DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new T[outputLength];
            path.Run(() => launch(output));
            Assert.True(expected.SequenceEqual(output),
                $"{path.Name}: expected [{Format(expected)}], got [{Format(output)}]");
        }
    }

    // Runs the launch on every path: the CPU paths return the classic value, the GPU any subset of it that holds the
    // calling lane (CUDA leaves the rest to the scheduler), lane giving the lane of each entry of the output. Entries
    // outside [classicBoundsFrom, classicBoundsTo) must match classic exactly on CUDA too (e.g., scalar slots).
    private static void RunWithinClassicBounds(int outputLength, Action<uint[]> launch, uint[] classic,
        Func<int, int> lane, int classicBoundsFrom = 0, int classicBoundsTo = int.MaxValue,
        IReadOnlyList<DiffPathRunner>? paths = null)
    {
        foreach (var path in paths ?? DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new uint[outputLength];
            path.Run(() => launch(output));
            if (path.Path != DiffPath.Cuda)
            {
                Assert.True(classic.SequenceEqual(output),
                    $"{path.Name}: expected [{Format(classic)}], got [{Format(output)}]");
                continue;
            }

            for (int i = 0; i < outputLength; i++)
            {
                if (i < classicBoundsFrom || i >= classicBoundsTo)
                {
                    Assert.Equal(classic[i], output[i]);
                    continue;
                }

                var own = 1u << (lane(i) & 31);
                Assert.True(
                    classic[i] == 0u ? output[i] == 0u : (output[i] & own) != 0u && (output[i] & ~classic[i]) == 0u,
                    $"{path.Name}: entry {i} is 0x{output[i]:X8}, not within 0x{classic[i]:X8} with lane {lane(i) & 31}");
            }
        }
    }

    // Kept for testing Warp.ActiveMask(ActiveMaskScope.AnyIteration) once the scope overload is added.
    // The CPU paths return the classic value; the GPU may hold fewer lanes (as in RunWithinClassicBounds) or, where its
    // compiler proved that a statement cannot come back to the start of a loop, the lanes that reach the same call in
    // another pass of the loop: any set within upper that holds the calling lane. Entries outside
    // [boundsFrom, boundsTo) must match classic exactly on CUDA too (e.g., scalar slots).
    internal static void RunWithinLoopBounds(int outputLength, Action<uint[]> launch, uint[] classic, uint[] upper,
        Func<int, int> lane, int boundsFrom = 0, int boundsTo = int.MaxValue,
        IReadOnlyList<DiffPathRunner>? paths = null)
    {
        foreach (var path in paths ?? DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new uint[outputLength];
            path.Run(() => launch(output));
            if (path.Path != DiffPath.Cuda)
            {
                Assert.True(classic.SequenceEqual(output),
                    $"{path.Name}: expected [{Format(classic)}], got [{Format(output)}]");
                continue;
            }

            for (int i = 0; i < outputLength; i++)
            {
                if (i < boundsFrom || i >= boundsTo)
                {
                    Assert.Equal(classic[i], output[i]);
                    continue;
                }

                var own = 1u << (lane(i) & 31);
                Assert.True(
                    classic[i] == 0u ? output[i] == 0u : (output[i] & own) != 0u && (output[i] & ~upper[i]) == 0u,
                    $"{path.Name}: entry {i} is 0x{output[i]:X8}, not within 0x{upper[i]:X8} with lane {lane(i) & 31}");
            }
        }
    }

    // Checks exact scalar flags in [0..flagCount) on all paths, exact masks on CPU, and classic-bound masks on CUDA
    private static void RunFlagsAndMasksWithinClassicBounds(
        int flagCount,
        int outputLength,
        Action<uint[]> launch,
        uint[] classic)
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new uint[outputLength];
            path.Run(() => launch(output));
            if (path.Path != DiffPath.Cuda)
            {
                Assert.True(classic.SequenceEqual(output),
                    $"{path.Name}: expected [{Format(classic)}], got [{Format(output)}]");
                continue;
            }

            for (int i = 0; i < flagCount; i++)
            {
                Assert.Equal(classic[i], output[i]);
            }

            for (int i = flagCount; i < outputLength; i++)
            {
                var own = 1u << (i & 31);
                Assert.True(
                    classic[i] == 0u ? output[i] == 0u : (output[i] & own) != 0u && (output[i] & ~classic[i]) == 0u,
                    $"{path.Name}: entry {i} is 0x{output[i]:X8}, not within 0x{classic[i]:X8} with lane {i & 31}");
            }
        }
    }

    private static string Format<T>(T[] values) =>
        string.Join(", ", values.Select(static v => v is uint u ? $"0x{u:X8}" : $"{v}"));

    // Runs the launch on the CPU paths of this build and checks the error of each; the release CUDA build does not check
    // the forms that CUDA leaves undefined
    private static void AssertErrorOnCpuPaths<T>(Action<T[]> launch, int outputLength, params string[] fragments)
    {
        var cpuPaths = DiffPaths.Available.Where(static p => p.Path != DiffPath.Cuda).ToArray();
        Skip.If(cpuPaths.Length == 0, "The release CUDA build does not check shuffles that read a lane that does not take part");
        foreach (var path in cpuPaths)
        {
            path.Preflight?.Invoke();
            var output = new T[outputLength];
            var ex = Assert.Throws<InvalidOperationException>(() => path.Run(() => launch(output)));
            foreach (var fragment in fragments)
            {
                Assert.True(ex.Message.Contains(fragment, StringComparison.Ordinal),
                    $"{path.Name}: '{fragment}' is not in: {ex.Message}");
            }
        }
    }

    // value for the lanes of a warp of 32 that select, 0 for the others
    // The value on the lanes whose bit is set in the mask and zero on the other lanes
    private static uint[] OnLanes(uint lanes, uint value) =>
        PerLane(32, t => ((lanes >> t) & 1u) != 0u, value);

    // The paths without the managed one, which has no state machine for a struct member or a function of another assembly
    // that reaches Warp.ActiveMask(); skips the test when this build has no other
    private static IReadOnlyList<DiffPathRunner> PathsWithoutManaged()
    {
        var paths = DiffPaths.Available.Where(static path => path.Path != DiffPath.Managed).ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs a struct member or a library function that reads the mask.");
        return paths;
    }

    // The CUDA path alone: the CPU paths make the lanes of a collective wait for each other by visit, and the lanes of
    // a goto loop that come from different iterations of an inner loop have visited the call a different number of times
    private static IReadOnlyList<DiffPathRunner> CudaPathOnly()
    {
        var paths = DiffPaths.Available.Where(static path => path.Path == DiffPath.Cuda).ToArray();
        Skip.If(paths.Length == 0, "Only the CUDA path runs a collective over the lanes of one iteration of such a loop.");
        return paths;
    }

    private static uint[] PerLane(int lanes, Func<int, bool> select, uint value) =>
        Enumerable.Range(0, lanes).Select(t => select(t) ? value : 0u).ToArray();

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_InBranch_ReturnsTheLanesOfTheBranch() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchInBranchKernel(output, blockDimX: 32),
            PerLane(32, static t => t < 4, 0xFu));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AfterEarlyReturn_LeavesTheExitedLanesOut() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchAfterEarlyReturnKernel(output, blockDimX: 32),
            PerLane(32, static t => t < 4, 0xFu));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_DeviceFunctionOnBothSides_ReturnsTheLanesOfEachSide() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchDeviceFunctionOnBothSidesKernel(output, blockDimX: 32),
            Enumerable.Range(0, 32).Select(static t => t < 4 ? 0x0000000Fu : 0xFFFFFFF0u).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_BothSidesOfBranch_ReturnsTheLanesOfEachSide() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchBothSidesKernel(output, blockDimX: 64),
            Enumerable.Range(0, 64).Select(static t => (t & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_AfterBranch_ReturnsEveryLane()
    {
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var side = new uint[32];
            var output = new uint[32];
            path.Run(() => WarpActiveMaskDifferentialKernels.LaunchAfterBranchKernel(side, output, blockDimX: 32));
            Assert.True(output.All(static m => m == 0xFFFFFFFFu), $"{path.Name}: got [{Format(output)}]");
            Assert.Equal(PerLane(32, static t => t < 4, 1u), side);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_DivergentLoop_ReturnsTheLanesOfEachIteration()
    {
        // Iteration k: the lanes t with t % 4 >= k
        uint[] masks = [0xFFFFFFFFu, 0xEEEEEEEEu, 0xCCCCCCCCu, 0x88888888u];
        var expected = new uint[128];
        for (int t = 0; t < 32; t++)
        {
            for (int k = 0; k <= t % 4; k++)
            {
                expected[t * 4 + k] = masks[k];
            }
        }

        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchDivergentLoopKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AfterDivergentLoop_ReturnsEveryLane()
    {
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            expected[t * 2] = 0xFFFFFFFFu;
            expected[t * 2 + 1] = (uint)((t % 4) * (t % 4 + 1) / 2);
        }

        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchAfterDivergentLoopKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AlternatingBranchInLoop_ReturnsTheLanesOfEachIteration()
    {
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            for (int k = 0; k < 2; k++)
            {
                if (((t + k) & 1) == 0)
                {
                    expected[t * 2 + k] = k == 0 ? 0x55555555u : 0xAAAAAAAAu;
                }
            }
        }

        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchAlternatingBranchInLoopKernel(output, blockDimX: 32),
            expected);
    }

    // The GPU does not run the lanes together again after the inner loop here: in the second outer iteration it gives
    // 0x77777777 and 0x88888888 where the classic value is 0xFFFFFFFF (RTX 3070 Ti, sm_86, CUDA 13.4), a subset that CUDA
    // allows (Independent Thread Scheduling)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_NestedLoop_KeepsTheOuterIterationsApart()
    {
        var expected = new uint[256];
        for (int t = 0; t < 32; t++)
        {
            for (int o = 0; o < 2; o++)
            {
                for (int k = 0; k < t % 4 + o; k++)
                {
                    expected[t * 8 + o * 4 + k] = ComputeMask(o, k);
                }
            }
        }

        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchNestedLoopKernel(output, blockDimX: 32),
            expected, static i => i / 8);

        static uint ComputeMask(int o, int k)
        {
            uint mask = 0u;
            for (int u = 0; u < 32; u++)
            {
                mask |= u % 4 + o > k ? 1u << u : 0u;
            }

            return mask;
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ContinueInLoop_StartsEachIterationTogether()
    {
        var expected = new uint[192];
        for (int t = 0; t < 32; t++)
        {
            for (int k = 0; k < 3; k++)
            {
                uint clear = 0u;
                for (int u = 0; u < 32; u++)
                {
                    clear |= ((u >> k) & 1) == 0 ? 1u << u : 0u;
                }

                bool taken = ((t >> k) & 1) == 0;
                expected[t * 6 + k * 2 + (taken ? 0 : 1)] = taken ? clear : ~clear;
            }
        }

        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchContinueInLoopKernel(output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakInLoop_ReturnsTheLanesOfEachIterationAndEveryLaneAfter()
    {
        // Iteration k: the lanes t with t % 4 > k; after the loop, every lane
        uint[] masks = [0xEEEEEEEEu, 0xCCCCCCCCu, 0x88888888u];
        var expected = new uint[128];
        for (int t = 0; t < 32; t++)
        {
            for (int k = 0; k < t % 4; k++)
            {
                expected[t * 4 + k] = masks[k];
            }

            expected[t * 4 + 3] = 0xFFFFFFFFu;
        }

        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakInLoopKernel(output, blockDimX: 32),
            expected, static i => i / 4);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_Switch_ReturnsTheLanesOfEachSection()
    {
        uint[] masks = [0x49249249u, 0x92492492u, 0x24924924u];
        var expected = Enumerable.Range(0, 64).Select(i => i < 32 ? masks[i % 3] : 0xFFFFFFFFu).ToArray();
        RunWithinClassicBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchKernel(output, blockDimX: 32),
            expected, static i => i);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_EarlyReturnFromDeviceFunction_MeetsTheOtherLanesAfterTheCall()
    {
        var expectedEarly = PerLane(32, static t => t < 4, 0x0000000Fu);
        var expected = Enumerable.Range(0, 64).Select(static i => i < 4 ? 1u : i < 32 ? 0xFFFFFFF0u : 0xFFFFFFFFu).ToArray();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var early = new uint[32];
            var output = new uint[64];
            path.Run(() => WarpActiveMaskDifferentialKernels.LaunchEarlyReturnFromDeviceFunctionKernel(early, output,
                blockDimX: 32));
            Assert.True(expectedEarly.SequenceEqual(early), $"{path.Name}: got early [{Format(early)}]");
            Assert.True(expected.SequenceEqual(output), $"{path.Name}: got [{Format(output)}]");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_DataBranch_ReturnsTheLanesWhoseDataSelectsIt()
    {
        var data = Enumerable.Range(0, 32).Select(static t => t % 3 == 0 ? 1 : 0).ToArray();
        RunOnEveryPath(32,
            output => WarpActiveMaskDifferentialKernels.LaunchDataBranchKernel(data, output, blockDimX: 32),
            PerLane(32, static t => t % 3 == 0, 0x49249249u));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Ballot_ActiveMaskInBranch_VotesAmongTheLanesOfTheBranch() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchBallotWithActiveMaskKernel(output, blockDimX: 32),
            PerLane(32, static t => t < 4, 0x5u));

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_AfterSyncWarp_ReturnsTheLanesOfTheBranch() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchAfterSyncWarpKernel(output, blockDimX: 32),
            PerLane(32, static t => t < 4, 0xFu));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ShuffleXorSync_ActiveMaskOfEachHalf_ShufflesWithinTheHalf()
    {
        var input = Enumerable.Range(0, 32).Select(static t => t * 10 + 1).ToArray();
        var expectedMasks = Enumerable.Range(0, 32).Select(static t => t < 16 ? 0x0000FFFFu : 0xFFFF0000u).ToArray();
        var expected = Enumerable.Range(0, 32)
            .Select(t => (input[t] + input[t ^ 1]) * (t < 16 ? 1 : 3))
            .ToArray();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var masks = new uint[32];
            var output = new int[32];
            path.Run(() => WarpActiveMaskDifferentialKernels.LaunchHalvesKernel(input, masks, output, blockDimX: 32));
            Assert.True(expectedMasks.SequenceEqual(masks), $"{path.Name}: got masks [{Format(masks)}]");
            Assert.Equal(expected, output);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GridStrideLoopLastRound_ReturnsTheLanesLeftInTheLoop()
    {
        // One block of 64 threads, 80 elements: the second round runs lanes 0..15 of warp 0
        var expected = Enumerable.Range(0, 80).Select(static i => i < 64 ? 0xFFFFFFFFu : 0x0000FFFFu).ToArray();
        RunOnEveryPath(80,
            static output => WarpActiveMaskDifferentialKernels.LaunchGridStrideLoopKernel(output, 80, blockDimX: 64),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GridStrideReduce_ReducesTheLanesLeftInTheLoop()
    {
        var input = Enumerable.Range(0, 80).Select(static i => i % 7 == 3 ? 1u << (i % 32) : 0u).ToArray();
        var expected = new uint[80];
        for (int i = 0; i < 80; i++)
        {
            // The lanes that run the same round together: 0..31, 32..63, then 64..79
            int start = i < 64 ? i & ~31 : 64;
            int end = i < 64 ? start + 32 : 80;
            for (int j = start; j < end; j++)
            {
                expected[i] |= input[j];
            }
        }

        RunOnEveryPath(80,
            output => WarpActiveMaskDifferentialKernels.LaunchGridStrideReduceKernel(input, output, 80, blockDimX: 64),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_PartialWarp_ReturnsTheLanesThatExist() =>
        RunOnEveryPath(40,
            static output => WarpActiveMaskDifferentialKernels.LaunchPartialWarpKernel(output, blockDimX: 40),
            Enumerable.Range(0, 40).Select(static t => t < 32 ? 0xFFFFFFFFu : 0xFFu).ToArray());

    // A lane leaves the loop by break outer, or continues outer; the lanes of one iteration meet at the end of its body,
    // and every lane meets the others where the loop ends (#1990)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LabeledBreakAndContinue_StartsEachIterationWithTheLanesLeft()
    {
        // The lanes in the loop at the start of the iteration, and those that run its inner loop to the end
        static bool InLoop(int lane, int iteration) => ((lane >> 2) & 1) == 1 || lane % 4 >= iteration;
        static bool PassesInnerLoop(int lane, int iteration) => ((lane >> 2) & 1) == 0 && lane % 4 > iteration;

        var expected = new uint[256];
        for (int t = 0; t < 32; t++)
        {
            for (int i = 0; i < 3; i++)
            {
                uint start = 0u;
                uint passing = 0u;
                for (int u = 0; u < 32; u++)
                {
                    start |= InLoop(u, i) ? 1u << u : 0u;
                    passing |= PassesInnerLoop(u, i) ? 1u << u : 0u;
                }

                expected[(t * 8) + i] = InLoop(t, i) ? start : 0u;
                expected[(t * 8) + 3 + i] = PassesInnerLoop(t, i) ? passing : 0u;
            }

            expected[(t * 8) + 6] = 0xFFFFFFFFu;
        }

        RunWithinClassicBounds(256,
            static output => LabeledJumpDifferentialKernels.LaunchActiveMaskAfterALabeledBreak(output, blockDimX: 32),
            expected, static i => i / 8);
    }

    // The shuffles of GpuBigIntCmpKernels.IsZeroKernel read lanes 16..31 in the last round, which have left the loop
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ShuffleDownSync_GridStrideTailReadsExitedLane_FailsOnTheCpuPaths()
    {
        var input = new uint[80];
        AssertErrorOnCpuPaths<uint>(
            output => WarpActiveMaskDifferentialKernels.LaunchGridStrideShuffleTailKernel(input, output, 80, blockDimX: 64),
            80, "Warp.ShuffleDownSync", "reads lane 16 of warp 0, which has exited");
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ShuffleXorSync_SourceLaneOutsideActiveMask_FailsOnTheCpuPaths() =>
        AssertErrorOnCpuPaths<int>(
            static output => WarpActiveMaskDifferentialKernels.LaunchShuffleOutsideActiveMaskKernel(output, blockDimX: 32),
            32, "Warp.ShuffleXorSync", "reads lane 16 of warp 0, which does not take part");

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_UniformSwitchBreak_ReconvergesAfterSwitch() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchUniformSwitchBreakKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_UniformSwitchGotoCase_ReconvergesAfterSwitch() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchUniformSwitchGotoCaseKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_UniformSwitchLabeledBreak_ReconvergesAfterSwitch() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchUniformSwitchLabeledBreakKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_UniformSwitchBreakShuffle_ShufflesAcrossAllLanes() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchUniformSwitchBreakShuffleKernel(
                output, 0, blockDimX: 32),
            Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_ForwardGoto_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoKernel(output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoOutOfUniformIf_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoOutOfUniformIfKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoFromBranchWithSplit_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoFromBranchWithSplitKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_TwoGotosOneLabel_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoGotosOneLabelKernel(output, blockDimX: 32),
            PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu)
                .Concat(PerLane(32, static t => (t & 3) == 0 || (t & 3) == 3, 0x99999999u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_CrossingGotos_ReconvergesAtBothLabels()
    {
        var expected = PerLane(32, static t => (t & 1) == 0, 0x55555555u)
            .Concat(PerLane(32, static t => (t & 3) == 0, 0x11111111u))
            .Concat(PerLane(32, static t => (t & 1) == 1 || (t & 3) == 0, 0xBBBBBBBBu))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .ToArray();

        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchCrossingGotosKernel(output, blockDimX: 32),
            expected, static i => i);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoOutOfLoopInRange_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoOutOfLoopInRangeKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    // The label of the other section is found and the jump leaves only the inner regions (the lowering used to fail
    // here). Both ways into the label take the same number of split points, so the masks match by symmetry; a second
    // way into a section with a different count is not reconverged yet
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoToOtherSection_ReconvergesAtSiblingLabel() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoToOtherSectionKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 4) == 0 && (t & 1) == 0, 0x05050505u)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 1) == 1, 0x0A0A0A0Au))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_ForwardGotoShuffle_ShufflesAcrossAllLanes() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoShuffleKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoBackToRangeStart_ReconvergesAfterTheLoop() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoBackToRangeStartKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ForwardGotoOverLongerNestedBlock_SkipsTheBlock() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoOverNestedBlockKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 1) == 0, 4u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoInsideFirstStatementOfRange_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoInsideFirstStatementOfRangeKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ForwardGotoFromDoublyLabeledStatement_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoFromDoublyLabeledStatementKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ForwardGotoIntoRangeMiddle_ReconvergesAtBothLabels() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoIntoRangeMiddleKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_BackwardGotoLoop_ReconvergesAfterTheLoop() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchBackwardGotoKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 1) == 0 ? 0xFFFFFFFFu : 0xAAAAAAAAu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoLoopWithExit_ReconvergesAfterBoth() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopWithExitKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 3) == 1 ? 0x22222222u : 0xFFFFFFFFu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    // On CUDA, each iteration of the goto loop carries a distinct key, so m1 holds only the lanes of that pass.
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_TwoBackwardGotosToSameLabel_ReconvergesAfterLatestGoto() =>
        RunWithinClassicBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoBackwardGotosKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 3) == 0 ? 0x55555555u : 0xEEEEEEEEu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray(),
            static i => i & 31);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_DoublyLabeledGotoLoop_ReopensInnerRangeOnSecondIteration() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchDoublyLabeledGotoLoopKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 1) == 1 ? 0u : ((t & 2) == 0 ? 0x11111111u : 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoLoopExitAfterSplit_ReconvergesAfterBoth() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopExitAfterSplitKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 4) == 0 && (t & 1) == 1 ? 0x0A0A0A0Au : 0xFFFFFFFFu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_ForwardGotoToLoopHead_ReconvergesBeforeAndAfterLoop() =>
        RunFlagsAndMasksWithinClassicBounds(32, 96,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoToLoopHeadKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 2) == 0 ? 1u : 0u)
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0xFFFFFFFFu : 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInsideLabeledStatement_ReconvergesAfterTheLoop() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopInsideLabeledStatementKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopAtKernelEnd_RecordsEachIteration() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopAtKernelEndKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_NestedGotoLoops_ReconvergesAfterInnerAndOuter() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchNestedGotoLoopsKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 1) == 0 ? 0xFFFFFFFFu : 0xAAAAAAAAu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoBackToRangeStartWithoutSplit_LeavesAndReentersRange() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoBackToRangeStartWithoutSplitKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopOverNestedBlock_ClosesOnlyInOuterList() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopOverNestedBlockKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 1) == 0 ? 0xFFFFFFFFu : 0xAAAAAAAAu)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 5u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ChainedLabelDoubleLoopOnSplit_ReconvergesAfterBothLoops()
    {
        var expected = Enumerable.Range(0, 32)
            .Select(static t => (t & 3) switch
            {
                0 => 0xFFFFFFFFu,
                3 => 0x88888888u,
                _ => 0xEEEEEEEEu
            })
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .ToArray();
        RunWithinClassicBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchChainedLabelDoubleLoopOnSplitKernel(
                output, blockDimX: 32),
            expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ChainedLabelSplitWithForwardGoto_ReconvergesBeforeAndAfterLoop() =>
        RunFlagsAndMasksWithinClassicBounds(32, 96,
            static output => WarpActiveMaskDifferentialKernels.LaunchChainedLabelSplitWithForwardGotoKernel(
                output, blockDimX: 32),
            Enumerable.Range(0, 32)
                .Select(static t => (t & 2) == 0 ? 1u : 0u)
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0xFFFFFFFFu : 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    private static uint[] ExpectedReenteredBranchMasks()
    {
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            expected[t * 2] = t == 2 ? 0x00000004u : 0u;
            expected[t * 2 + 1] = (t & 3) switch
            {
                1 => 0xAAAAAAAAu,
                2 or 3 => 0xCCCCCCCCu,
                _ => 0u
            };
        }

        return expected;
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReenteredBranchInLoop_ReconvergesAllLanesOfIteration() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchReenteredBranchInLoopKernel(
                output, blockDimX: 32),
            ExpectedReenteredBranchMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReenteredDeviceFunctionInLoop_ReconvergesAllLanesOfIteration() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchReenteredDeviceFunctionInLoopKernel(
                output, blockDimX: 32),
            ExpectedReenteredBranchMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReenteredSwitchInLoop_ReconvergesAllLanesOfIteration() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchReenteredSwitchInLoopKernel(
                output, blockDimX: 32),
            ExpectedReenteredBranchMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReenteredInnerLoopInLoop_ReconvergesAllLanesOfIteration() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchReenteredInnerLoopInLoopKernel(
                output, blockDimX: 32),
            ExpectedReenteredBranchMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReenteredBranchWithEarlyReturn_ExcludesExitedLane()
    {
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            expected[t * 2] = t == 2 ? 0x00000004u : 0u;
            expected[t * 2 + 1] = t == 6
                ? 0x0000DEADu
                : (t & 3) switch
                {
                    1 => 0xAAAAAAAAu,
                    2 or 3 => 0xCCCCCC8Cu,
                    _ => 0u
                };
        }

        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchReenteredBranchWithEarlyReturnKernel(
                output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReenteredBranchWithForwardGoto_ReconvergesAtLabel() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchReenteredBranchWithForwardGotoKernel(
                output, blockDimX: 32),
            ExpectedReenteredBranchMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_RangeRestartWithSplitAfterLabel_ReconvergesAfterLoop() =>
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchRangeRestartWithSplitAfterLabelKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopReenteredFromBranch_ReconvergesAfterInnerBranch()
    {
        var expected = PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu)
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu))
            .ToArray();
        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopReenteredFromBranchKernel(
                output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ThreeLevelReenteredBranch_ReconvergesAtEachLevel()
    {
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            expected[t * 2] = t == 14 ? 0x00004000u : 0u;
            for (int i = 0; i < 2; i++)
            {
                if (((t >> i) & 1) != 1)
                {
                    continue;
                }

                for (int j = 0; j < 2; j++)
                {
                    if (((t >> (2 + j)) & 1) == 1)
                    {
                        uint mask = 0u;
                        for (int s = 0; s < 32; s++)
                        {
                            if (((s >> i) & 1) == 1 && ((s >> (2 + j)) & 1) == 1)
                            {
                                mask |= 1u << s;
                            }
                        }

                        expected[t * 2 + 1] = mask;
                    }
                }
            }
        }

        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchThreeLevelReenteredBranchKernel(
                output, blockDimX: 32),
            expected);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoCaseJoin_ReconvergesAtTargetSection() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoCaseJoinKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoCaseToEarlierSection_ReconvergesAtTargetSection() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoCaseToEarlierSectionKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu)
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoLabelJoin_ReconvergesAtTargetLabel() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLabelJoinKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoDefaultJoin_ReconvergesAtDefaultSection() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoDefaultJoinKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoCaseChain_ReconvergesAtEachSection() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoCaseChainKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => t % 3 == 0, 0x49249249u)
                .Concat(PerLane(32, static t => t % 3 == 0, 0x49249249u))
                .Concat(PerLane(32, static t => t % 3 != 2, 0xDB6DB6DBu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_TwoSourcesOneJoin_ReconvergesBothSourcesWithDirectLanes() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoSourcesOneJoinKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => t % 3 == 0, 0x49249249u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => t % 3 == 2, 0x24924924u))
                .Concat(PerLane(32, static t => t % 3 == 2, 0x24924924u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ConditionalGotoCase_LeavesBreakLanesBeforeJoin() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchConditionalGotoCaseKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 3) == 0, 0x11111111u))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoCaseJoinShuffle_ShufflesAcrossAllLanes() =>
        RunOnEveryPath(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoCaseJoinShuffleKernel(
                output, 0, blockDimX: 32),
            Enumerable.Range(0, 32).Select(static t => t ^ 1).ToArray());

    // The CPU paths join the lanes that jump to case 1 with those that enter it from the switch (m1 = 0xD34D34D3). CUDA
    // keeps them apart there: m1 is 0x41041041 for the lanes that jumped and 0x92492492 for the others, each a subset of
    // the classic value that holds the calling lane; every other entry is the same on every path
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SkippedJoinGotoCase_LeavesSkippedJoinOnOuterJump() =>
        RunWithinClassicBounds(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchSkippedJoinGotoCaseKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => t % 3 == 0, 0x49249249u)
                .Concat(PerLane(32, static t => t % 3 == 0 && (t & 1) == 1, 0x08208208u))
                .Concat(PerLane(32, static t => t % 3 == 1 || (t % 3 == 0 && (t & 1) == 0), 0xD34D34D3u))
                .Concat(PerLane(32, static t => t % 3 == 2 || (t % 3 == 0 && (t & 1) == 1), 0x2CB2CB2Cu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray(),
            static i => i & 31);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BackwardGotoToJoinLabel_ReconvergesOnceAtTheJoin() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchBackwardGotoToJoinLabelKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 2u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    // t % 3 == 0 (A) and the lanes of section 1 that jump to case 0 (t & 4 == 0, t & 8 != 0) meet at case 0; the other
    // lanes of section 1 and the default lanes meet at shared, those of section 1 by a forward goto. CUDA keeps the lanes
    // that reach shared without a jump (0x00090002) apart from those that jump there (0xB4D269B4)
    private static uint[] ForwardGotoToSwitchJoinLabelExpected() =>
        PerLane(32, static t => t % 3 == 0 || (t % 3 == 1 && (t & 12) == 8), 0x4B249649u)
            .Concat(PerLane(32, static t => t % 3 == 1 && (t & 12) == 0, 0x00090002u))
            .Concat(PerLane(32, static t => t % 3 == 2 || (t % 3 == 1 && (t & 12) != 8), 0xB4DB69B6u))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .ToArray();

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ForwardGotoToSwitchJoinLabel_ArrivesAtTheRangeWithItsSwitchJoins() =>
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoToSwitchJoinLabelKernel(
                output, 0, blockDimX: 32),
            ForwardGotoToSwitchJoinLabelExpected(),
            static i => i & 31);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ForwardGotoToSwitchJoinLabelInDeviceFunction_ArrivesAtTheRangeWithItsSwitchJoins() =>
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchForwardGotoToSwitchJoinLabelInDeviceFunctionKernel(
                output, 0, blockDimX: 32),
            ForwardGotoToSwitchJoinLabelExpected(),
            static i => i & 31);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_SelfGotoCaseRetry_LoopsBackToTheSectionHead() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchSelfGotoCaseRetryKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 3) == 0, 0x55555555u)
                .Zip(PerLane(32, static t => (t & 3) == 2, 0x44444444u), static (a, b) => a | b)
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 1 ? 0u : 1u + (uint)((t >> 1) & 1)))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    // The lanes that take the goto ((t & 3) != 0) write slots 1 and 2 on their own; every lane meets right after the if
    // that holds the goto, inside the block (slot 3), as on the GPU. n is 3 for them, 0 for the others
    private static uint[] GotoLoopEndingInBlockExpected(int allLaneSlots) =>
        PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, allLaneSlots).SelectMany(static _ => PerLane(32, static _ => true, 0xFFFFFFFFu)))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) != 0 ? 3u : 0u))
            .ToArray();

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_GotoLoopEndingInBlock_ReconvergesInsideTheBlock() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInBlockKernel(
                output, blockDimX: 32),
            GotoLoopEndingInBlockExpected(2));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInNestedBlock_ReconvergesInsideTheInnerBlock() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInNestedBlockKernel(
                output, blockDimX: 32),
            GotoLoopEndingInBlockExpected(3));

    // The lanes with (t & 3) == 1 (B) take the first goto, those with (t & 3) == 2 (C) the second, the others (A) none.
    // B and C meet at L1 the second time (0x66666666); between the gotos the GPU runs them apart (they fail different
    // operands of the first goto's condition). Every lane meets after the second goto (slot 4).
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInBlockWithTwoGotos_ReconvergesAfterTheLastGoto() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInBlockWithTwoGotosKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static _ => false, 0u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) is 1 or 2 ? 0x66666666u : 0xDDDDDDDDu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) is 1 or 2 ? 2u : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInIf_ReconvergesAfterTheGotoInsideTheIf() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInIfKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInIfElse_ReconvergesInTheBranchOfTheGoto() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInIfElseKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInNestedIf_ReconvergesAtEachLevel() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInNestedIfKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 12) == 0 && (t & 3) != 0, 0x000E000Eu))
                .Concat(PerLane(32, static t => (t & 12) == 0 && (t & 3) != 0, 0x000E000Eu))
                .Concat(PerLane(32, static t => (t & 12) == 0, 0x000F000Fu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 12) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInElseIf_ReconvergesInTheMiddleBranch() =>
        RunOnEveryPath(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInElseIfKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 12) == 8 && (t & 3) != 0, 0x0E000E00u))
                .Concat(PerLane(32, static t => (t & 12) == 8 && (t & 3) != 0, 0x0E000E00u))
                .Concat(PerLane(32, static t => (t & 12) == 0, 0x000F000Fu))
                .Concat(PerLane(32, static t => (t & 12) == 8, 0x0F000F00u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 12) == 8 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_NestedGotoLoopsEndingInIf_ReconvergesInsideTheIfOnEveryOuterPass() =>
        RunOnEveryPath(320,
            static output => WarpActiveMaskDifferentialKernels.LaunchNestedGotoLoopsEndingInIfKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 2) != 0, 0xCCCCCCCCu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 1) != 0, 0x0A0A0A0Au))
                .Concat(PerLane(32, static t => (t & 2) != 0, 0xCCCCCCCCu))
                .Concat(PerLane(32, static t => (t & 7) == 3, 0x08080808u))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 2) != 0, 0x0C0C0C0Cu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 2) != 0, 1u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInIfInDeviceFunction_ReconvergesInsideTheIf() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInIfInDeviceFunctionKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInIfThenForwardGoto_ReconvergesBeforeTheForwardGoto() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopEndingInIfThenForwardGotoKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 4) != 0 ? 8u : (t & 3) != 0 ? 3u : 0u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftByForwardGotoBlock_RunsTheBlockPerPass() =>
        // Slot 4 is the leaving block: the CPU paths return the lanes of every pass, CUDA any subset that holds the
        // calling lane
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftByForwardGotoBlockKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 7) != 0, 0xFEFEFEFEu))
                .Concat(PerLane(32, static t => (t & 7) > 1, 0xFCFCFCFCu))
                .Concat(PerLane(32, static t => (t & 7) > 2, 0xF8F8F8F8u))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_TwoBackwardGotosWithHeaderMask_ReconvergesAtLabel() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoBackwardGotosWithHeaderMaskKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_TwoBackwardGotosSameOperandFirst_ReconvergesAtLabelAndBetweenGotos() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoBackwardGotosSameOperandFirstKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 1u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BackwardGotosInBothBranches_ReconvergesAtLabel() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBackwardGotosInBothBranchesKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) is 0 or 1, 0x33333333u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) switch
                {
                    0 => 0x11111111u,
                    2 => 0x55555555u,
                    _ => 0u
                }))
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) is 0 or 1, 1u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_TwoBackwardGotosWithMaskInFirstGoto_ReconvergesAtLabel() =>
        RunWithinClassicBounds(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoBackwardGotosWithMaskInFirstGotoKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 1u : 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_TwoBackwardGotosWithStore_ReconvergesAtLabelAndBetweenGotos() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchTwoBackwardGotosWithStoreKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 1u : 2u))
                .Concat(PerLane(32, static _ => true, 1u))
                .Concat(PerLane(32, static t => (t & 3) != 0, 2u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopReenteredFromBranchPerPass_SeparatesPasses() =>
        RunWithinClassicBounds(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopReenteredFromBranchPerPassKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu)
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static t => (t & 1) == 1, 0xAAAAAAAAu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ChainedHeaderForwardEntryTwoBackwardGotos_ReconvergesAtHeader() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchChainedHeaderForwardEntryTwoBackwardGotosKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 16) == 0 ? 1u : 2u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) != 0 ? ((t & 16) == 0 ? 2u : 3u) : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughForLoop_SeparatesPasses() =>
        RunOnEveryPath(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughForLoopKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
                .Concat(PerLane(32, static t => (t & 3) is 0 or 3, 0x99999999u))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 1u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughForLoopSamePass_KeepsPassSeparated() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughForLoopSamePassKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 4u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantFalseDoLoop_ReconvergesInsideDoBody() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantFalseDoLoopKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughFlagAndBreak_ReconvergesAfterLoop() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughFlagAndBreakKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 4u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoop_RunsWithinClassicBounds()
    {
        var classic = PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 4u))
            .ToArray();

        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopKernel(
                output, blockDimX: 32),
            classic,
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 160);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughLoopWithFixedCondition_RunsWithinClassicBounds()
    {
        var classic = PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 2u))
            .ToArray();

        RunWithinClassicBounds(288,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughLoopWithFixedConditionKernel(
                output, 0, blockDimX: 32),
            classic,
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 224);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithRepeatedCondition_RunsWithinClassicBounds()
    {
        var classic = PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 2u))
            .ToArray();

        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopWithRepeatedConditionKernel(
                output, blockDimX: 32),
            classic,
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoop_RunsWithinClassicBounds()
    {
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftInsideForLoop_ReconvergesAtGateAndAfterLoop() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftInsideForLoopKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithEarlyReturnInForAndSecondGoto_ReconvergesAtGateAndAfterLoop() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopWithEarlyReturnInForAndSecondGotoKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 3) != 0) || ((t & 4) != 0 && (t & 8) == 0), 0x0EFE0EFEu))
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 3) != 0) || ((t & 4) != 0 && (t & 8) == 0), 0x0EFE0EFEu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 4) != 0 ? ((t & 8) == 0 ? 0x00F000F0u : 0xF0F0F0F0u) : 0u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 4) != 0 && (t & 8) == 0, 3u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithEarlyReturnInNestedFor_ReconvergesAtGateAndAfterOuterBreak() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopWithEarlyReturnInNestedForKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 3) != 0) || ((t & 4) != 0 && (t & 8) == 0), 0x0EFE0EFEu))
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 3) != 0) || ((t & 4) != 0 && (t & 8) == 0), 0x0EFE0EFEu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 4) != 0 ? ((t & 8) == 0 ? 0x00F000F0u : 0xF0F0F0F0u) : 0u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 4) != 0 && (t & 8) == 0, 3u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithContinueBeforeGateInFor_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopWithContinueBeforeGateInForKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 4u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithLabeledBreakIntoLoopInNestedFor_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopWithLabeledBreakIntoLoopInNestedForKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && ((t & 3) != 0 || (t & 8) == 0), 0x0E0F0E0Fu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 8) != 0, 0x0F000F00u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 8) == 0, 0x000F000Fu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 4) == 0 && (t & 8) == 0 ? ((t & 3) == 0 ? 2u : 4u) : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 160);

    // Slot 5 (160..191) is an unkeyed call after the loop whose nvcc BSYNC shifted due to neighboring __match_any_sync, returning a subset per Spec §6.5.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_NestedGotoLoopsWithForExitingInnerLoopBeforeGate_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchNestedGotoLoopsWithForExitingInnerLoopBeforeGateKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 3) != 0) || ((t & 4) != 0 && (t & 8) == 0), 0x0EFE0EFEu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 4) != 0 ? ((t & 8) == 0 ? 0x00F000F0u : 0xF0F0F0F0u) : 0u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 4) != 0 && (t & 8) == 0, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 192);

    // Slot 5 (160..191) is an unkeyed call after the loop whose nvcc BSYNC shifted due to neighboring __match_any_sync, returning a subset per Spec §6.5.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_NestedGotoLoopsWithContinueAndBreakExitingInnerLoop_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchNestedGotoLoopsWithContinueAndBreakExitingInnerLoopKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 16) == 0) || ((t & 4) != 0 && (t & 3) != 0), 0xE0E0EFEFu))
                .Concat(PerLane(32, static t => (t & 4) != 0 && (t & 3) != 0, 0xE0E0E0E0u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 4) == 0 ? ((t & 16) == 0 ? 0x00000F0Fu : 0x0F0F0F0Fu) : 0u))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 16) == 0, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithConditionalForwardGotoToMemberBeforeGate_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopWithConditionalForwardGotoToMemberBeforeGateKernel(output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => ((t & 4) == 0 && (t & 3) != 0) || (t & 8) == 0, 0x0EFF0EFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 8) != 0, 0x0F000F00u))
                .Concat(PerLane(32, static t => (t & 4) != 0 || (t & 8) == 0, 0xF0FFF0FFu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 8) != 0 ? 0u : ((t & 4) == 0 && (t & 3) != 0 ? 4u : 2u)))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 128);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithEarlyReturnInForInDeviceFunction_ReconvergesAtGateAndAfterCall() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopWithEarlyReturnInForInDeviceFunctionKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopTopLevelForwardGotoToMemberPastReturnGate_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopTopLevelForwardGotoToMemberPastReturnGateKernel(output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 8) != 0, 0xFF00FF00u))
                .Concat(PerLane(32, static t => (t & 8) == 0, 0x00FF00FFu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 8) == 0 && (t & 3) != 0 ? ((t & 4) == 0 ? 4u : 3u) : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInForForwardGotoToMemberPastBreakGate_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopInForForwardGotoToMemberPastBreakGateKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 8) != 0, 0x0F000F00u))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 8) == 0, 0x000F000Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 4) == 0 && (t & 3) != 0 ? ((t & 8) == 0 && (t & 1) == 0 ? 4u : 3u) : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopPlainBlockForwardGotoToMemberPastReturnGate_RunsEachPassApartBeforeTheGate() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopPlainBlockForwardGotoToMemberPastReturnGateKernel(output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 8) != 0, 0xFF00FF00u))
                .Concat(PerLane(32, static t => (t & 8) == 0, 0x00FF00FFu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 8) == 0 && (t & 3) != 0 ? ((t & 4) == 0 ? 4u : 3u) : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 32,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInSwitchSection_ReconvergesInsideSection() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopEndingInSwitchSectionKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInSwitchSectionWithoutDefault_ReconvergesInsideSection() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopEndingInSwitchSectionWithoutDefaultKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopEndingInUniformSwitchSection_ReconvergesInsideSection() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopEndingInUniformSwitchSectionKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInSwitchSectionWithSelfGotoCase_ReconvergesAtLoopLatch() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopInSwitchSectionWithSelfGotoCaseKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 4) == 0 ? ((t & 3) is 0 or 2 ? 0x0F0F0F0Fu : 0x0E0E0E0Eu) : 0u))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) == 2, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopLeftAfterContinue_ReconvergesAfterContinueAndIf() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchLoopLeftAfterContinueKernel(output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopWithBreakBlock_RunsBreakBlockPerIteration() =>
        RunOnEveryPath(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchLoopWithBreakBlockKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) >= 1, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) >= 2, 0xCCCCCCCCu))
                .Concat(PerLane(32, static t => (t & 3) >= 3, 0x88888888u))
                .Concat(Enumerable.Range(0, 32).Select(static t => 0x11111111u << (t & 3)))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_DoLoopLeftAfterContinueWithBottomTest_KeepsTrailingCallInLoop() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchDoLoopLeftAfterContinueWithBottomTestKernel(output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(Enumerable.Range(0, 32).Select(static t =>
                    (t & 4) == 0 ? ((t & 3) == 0 ? 0x01010101u : 0x0E0E0E0Eu) : 0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 3u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ContinueInLoopOfThreadDependentCount_MeetsAfterEachPass() =>
        RunOnEveryPath(288,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchContinueInLoopOfThreadDependentCountKernel(output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) >= 1, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) >= 2, 0xCCCCCCCCu))
                .Concat(PerLane(32, static t => (t & 3) >= 3, 0x88888888u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 3) >= 1 && (t & 4) == 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 3) >= 2 && (t & 4) != 0, 0xC0C0C0C0u))
                .Concat(PerLane(32, static t => (t & 3) >= 3 && (t & 4) == 0, 0x08080808u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ContinueBeforeTheOnlyMask_MeetsAfterLoop() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchContinueBeforeTheOnlyMaskKernel(output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu)
                .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
                .Concat(PerLane(32, static t => (t & 3) != 2, 0xBBBBBBBBu))
                .Concat(PerLane(32, static t => (t & 3) != 3, 0x77777777u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_TrailingForLoopLeftAfterContinue_ReconvergesWithoutDoubleLeave()
    {
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchTrailingForLoopLeftAfterContinueKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 8) == 0, 0x00FF00FFu)
                .Concat(PerLane(32, static t => (t & 28) == 0 && (t & 3) != 0, 0x0000000Eu))
                .Concat(PerLane(32, static t => (t & 28) == 0 && (t & 3) != 0, 0x0000000Eu))
                .Concat(PerLane(32, static t => (t & 28) == 0, 0x0000000Fu))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);

        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchTrailingForLoopLeftAfterContinueKernel(
                output, -3, blockDimX: 32),
            new uint[128]);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftByElseOfBackGoto_ReconvergesInTheElse() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftByElseOfBackGotoKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 1) != 0, 0xAAAAAAAAu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0x88888888u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftInsideForLoopWithBreak_RunsOnEveryPath() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftInsideForLoopWithBreakKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftInsideConstantFalseDoLoop_RunsOnEveryPath() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftInsideConstantFalseDoLoopKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftByElseOfLabeledBackOnlyBranch_ReconvergesInTheElse() =>
        RunOnEveryPath(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftByElseOfLabeledBackOnlyBranchKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 1) != 0, 0xAAAAAAAAu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0x88888888u))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftByElseOfIfThatFallsThrough_ReconvergesInTheElse() =>
        // Slots 0..3 are the else call: the CPU paths return the lanes of every pass, CUDA the lanes of one pass or any
        // other subset that holds the calling lane
        RunWithinClassicBounds(352,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftByElseOfIfThatFallsThroughKernel(
                output, 0, blockDimX: 32),
            OnLanes(0x55555555u, 0x7FFF7FFFu)
                .Concat(OnLanes(0x22222222u, 0x7FFF7FFFu))
                .Concat(OnLanes(0x08080808u, 0x7FFF7FFFu))
                .Concat(OnLanes(0x00800080u, 0x7FFF7FFFu))
                .Concat(OnLanes(0x80008000u, 0x80008000u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 1u))
                .Concat(OnLanes(0xAAAAAAAAu, 1u))
                .Concat(OnLanes(0x88888888u, 1u))
                .Concat(OnLanes(0x80808080u, 1u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 7) == 7 ? 3u : (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 128);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftAfterSkippingForwardGoto_RunsTheBlockPerPass() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftAfterSkippingForwardGotoKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 7) != 0, 0xFEFEFEFEu))
                .Concat(PerLane(32, static t => (t & 7) > 1, 0xFCFCFCFCu))
                .Concat(PerLane(32, static t => (t & 7) > 2, 0xF8F8F8F8u))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray(),
            static i => i & 31);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithBranchGateInForLoop_MeetsInTheElse() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopWithBranchGateInForLoopKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 224);

    // Slot 3 (96..127) is an unkeyed call whose nvcc BSYNC shifted due to neighboring __match_any_sync, returning a subset per Spec §6.5.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopWithBranchGateInSwitchSection_MeetsInTheElse() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopWithBranchGateInSwitchSectionKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 0x0E0E0E0Eu))
                .Concat(PerLane(32, static t => (t & 4) == 0, 0x0F0F0F0Fu))
                .Concat(PerLane(32, static t => (t & 4) != 0, 0xF0F0F0F0u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 4) == 0 && (t & 3) != 0, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 128);

    // The CUDA compiler shrinks this loop and joins every iteration into one call, so the GPU holds all the lanes of
    // the warp, while the CPU paths split the lanes by the number of back gotos (#2336 (Warp.ActiveMask() inside a loop with a
    // thread-dependent jump returns lanes of other iterations on CUDA)). The slot of n is outside the bounds.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftInsideForLoopWithoutBreak_StaysWithinLoopBounds() =>
        RunWithinLoopBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftInsideForLoopWithoutBreakKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0x22222222u))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0x88888888u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray(),
            PerLane(32, static t => (t & 1) == 0, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray(),
            static i => i & 31,
            boundsFrom: 0,
            boundsTo: 96);

    // The CUDA compiler shrinks this loop and joins every iteration into one call, so the GPU holds all the lanes of
    // the warp, while the CPU paths split the lanes by the number of back gotos (#2336 (Warp.ActiveMask() inside a loop with a
    // thread-dependent jump returns lanes of other iterations on CUDA)). The slot of n is outside the bounds.
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopLeftInsideForLoopWithRuntimeTrip_StaysWithinLoopBounds() =>
        RunWithinLoopBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopLeftInsideForLoopWithRuntimeTripKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static t => (t & 1) == 0, 0x55555555u)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0x22222222u))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0x88888888u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray(),
            PerLane(32, static t => (t & 1) == 0, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) == 1, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 3, 0xFFFFFFFFu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 3 ? 2u : (t & 1) != 0 ? 1u : 0u))
                .ToArray(),
            static i => i & 31,
            boundsFrom: 0,
            boundsTo: 96);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantEightForLoop_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantEightForLoopKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantSixtyFourForLoop_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantSixtyFourForLoopKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 2u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughFlagAndBreakConst_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(224,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughFlagAndBreakConstKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 4u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopDifferentIterations_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
                .Concat(PerLane(32, static t => (t & 3) is 0 or 3, 0x99999999u))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 1u))
                .ToArray(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ForLoopWithThreadVariantStart_RunsWithinClassicBoundsAndKeepsFirstPass()
    {
        var classic = Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0xFFFFFFFFu : 0u)
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0x55555555u : 0xFFFFFFFFu))
            .ToArray();
        // Slot 1 (entries 32..63) has all 32 lanes in iteration 1 and must match 0xFFFFFFFF exactly on CUDA too.
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchForLoopWithThreadVariantStartKernel(
                output, blockDimX: 32),
            classic,
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 32);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughWhileLoop_SeparatesPasses()
    {
        var classic = PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
            .Concat(PerLane(32, static t => (t & 3) is 0 or 3, 0x99999999u))
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 1u))
            .ToArray();

        RunOnEveryPath(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughWhileLoopKernel(
                output, blockDimX: 32),
            classic);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SwitchGotoCaseWithInnerFor_SeparatesPassesAndReconvergesAfterFor()
    {
        var classic = PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(Enumerable.Range(0, 32).Select(static t => (t & 3) == 0 ? 0x11111111u : 0xEEEEEEEEu))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .ToArray();

        // Slot 5 (160..191) is keyed by the switch section cycle (CPU has no section gate and only reconverges here when n retries match the inner for trip count), so CUDA returns 0x11111111 / 0xEEEEEEEE as a subset per Spec §6.5.
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchGotoCaseWithInnerForKernel(
                output, 0, blockDimX: 32),
            classic,
            static i => i & 31,
            classicBoundsFrom: 160,
            classicBoundsTo: 192);
    }

    // Lane n leaves the loop at the else branch after n continues: n = trailing ones of the lane id, at most 2
    private static uint[] ElseBreakAfterContinueExpected(uint after, int length)
    {
        var expected = new uint[length];
        for (int t = 0; t < 32; t++)
        {
            int n = (t & 1) == 0 ? 0 : (t & 2) == 0 ? 1 : 2;
            expected[t + 32 * n] = 0xFFFFFFFFu;
            expected[t + 96] = (uint)n;
            if (length > 128)
            {
                expected[t + 128] = after;
            }
        }

        return expected;
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseBreakAfterContinueInWhileTrue_MeetsTheLanesAtTheElse() =>
        RunOnEveryPath(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseBreakAfterContinueWhileTrueKernel(
                output, 0, blockDimX: 32),
            ElseBreakAfterContinueExpected(0xFFFFFFFFu, 160));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseBreakAfterContinueInForWithRuntimeTrip_MeetsTheLanesAtTheElseOnTheCpuPaths() =>
        RunWithinClassicBounds(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseBreakAfterContinueCounterForKernel(
                output, 0, blockDimX: 32),
            ElseBreakAfterContinueExpected(0xFFFFFFFFu, 160),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 96);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseBreakAfterContinueWithIndexCondition_MeetsTheLanesAtTheElseOnTheCpuPaths()
    {
        // Heads: pass 0 holds every lane, pass 1 the lanes that continued once, pass 2 the lanes that continued twice
        var expected = new uint[160];
        uint[] heads = [0xFFFFFFFFu, 0xAAAAAAAAu, 0x88888888u];
        for (int t = 0; t < 32; t++)
        {
            int n = (t & 1) == 0 ? 0 : (t & 2) == 0 ? 1 : 2;
            for (int i = 0; i <= n; i++)
            {
                expected[t + 32 * i] = heads[i];
            }

            expected[t + 96] = 0xFFFFFFFFu;
            expected[t + 128] = 0xFFFFFFFFu;
        }

        RunWithinClassicBounds(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseBreakAfterContinueIndexConditionKernel(
                output, 0, blockDimX: 32),
            expected,
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 128);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SwitchGotoDefaultCycle_SeparatesPasses() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchGotoDefaultCycleKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInOuterForWithForwardJump_ResetsCounterBeforeForwardGoto() =>
        RunOnEveryPath(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopInOuterForWithForwardJumpKernel(
                output, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static t => (t & 3) != 0, 0xEEEEEEEEu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SwitchGotoCasePostGoto_SeparatesPasses() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchGotoCasePostGotoKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SwitchGotoCaseElseBranch_SeparatesPasses() =>
        RunOnEveryPath(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchGotoCaseElseBranchKernel(
                output, 0, blockDimX: 32),
            PerLane(32, static _ => true, 0xFFFFFFFFu)
                .Concat(PerLane(32, static t => (t & 1) == 0, 0x55555555u))
                .Concat(Enumerable.Range(0, 32).Select(static t => (t & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseFallsToLoopEndAfterContinue_KeepsThePassesApart()
    {
        // The else branch can come back to the start of the loop, so it is no exit: the mask is the lanes of the pass
        uint[] passes = [0x55555555u, 0x33333333u, 0xFFFFFFFFu];
        var expected = new uint[160];
        for (int t = 0; t < 32; t++)
        {
            for (int i = 0; i < 3; i++)
            {
                bool continues = ((t >> i) & 1) != 0 && i < 2;
                expected[t + 32 * i] = continues ? 0u : passes[i];
            }

            expected[t + 96] = (uint)((t & 1) + ((t >> 1) & 1));
            expected[t + 128] = 0xFFFFFFFFu;
        }

        RunWithinClassicBounds(160,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseFallsToLoopEndAfterContinueKernel(
                output, 0, blockDimX: 32),
            expected,
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 96);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseReturnAfterContinue_MeetsTheLanesAtTheElse() =>
        RunOnEveryPath(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseReturnAfterContinueKernel(
                output, 0, blockDimX: 32),
            ElseBreakAfterContinueExpected(0u, 128));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseExitInSwitchSectionWithGateAfterContinue_KeepsTheGateOfTheLoop()
    {
        // Even lanes leave by the else branch in the pass they stop continuing (lanes 0 mod 4 in pass 0, 2 mod 4 in
        // pass 1); odd lanes meet at the statement after the continue of the second if, whatever pass they leave in
        var expected = new uint[96];
        for (int t = 0; t < 32; t++)
        {
            if ((t & 1) == 0)
            {
                expected[t] = (t & 2) == 0 ? 0x11111111u : 0x44444444u;
            }
            else
            {
                expected[t + 32] = 0xAAAAAAAAu;
                expected[t + 64] = 0xAAAAAAAAu;
            }
        }

        RunWithinClassicBounds(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseExitInSwitchSectionAndGateAfterContinueKernel(
                output, 0, blockDimX: 32),
            expected,
            static i => i & 31);
    }

    // Lanes with t % 3 != 2 leave at X (in pass 1 or 2), the others at Y (pass 2): each exit statement reads the lanes of
    // every pass that reach it. CUDA may return any subset that holds the calling lane
    private static uint[] ElseIfExitExpected(bool withAfterLoop)
    {
        const uint YLanes = 0x24924924u;
        var expected = PerLane(32, static t => t % 3 != 2, ~YLanes)
            .Concat(PerLane(32, static t => t % 3 == 2, YLanes));
        return (withAfterLoop ? expected.Concat(PerLane(32, static _ => true, 0xFFFFFFFFu)) : expected).ToArray();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseIfExitInWhile_ReadsTheLanesOfEveryPass()
    {
        var expected = ElseIfExitExpected(withAfterLoop: false);
        RunWithinLoopBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseIfExitWhileKernel(output, 1, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseIfExitInFor_ReadsTheLanesOfEveryPass()
    {
        var expected = ElseIfExitExpected(withAfterLoop: false);
        RunWithinLoopBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseIfExitForKernel(output, 1, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseIfExitInGotoLoop_ReadsTheLanesOfEveryPass()
    {
        var expected = ElseIfExitExpected(withAfterLoop: true);
        RunWithinLoopBounds(96,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseIfExitGotoKernel(output, 1, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ElseIfChainMiddleExit_ReadsTheLanesOfEveryPass()
    {
        // Slots 32..63 count the passes of each lane that took the first or the third branch
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            expected[t] = 0xFFFFFFFFu;
            for (int pass = 1; ; pass++)
            {
                if ((t & 4) != 0 && pass == 1)
                {
                    expected[32 + t]++;
                }
                else if (pass >= (t % 3) + 1)
                {
                    break;
                }
                else if ((t & 1) == 0)
                {
                    expected[32 + t]++;
                }
            }
        }

        RunWithinLoopBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchElseIfChainMiddleExitKernel(output, blockDimX: 32),
            expected, expected, static i => i & 31, boundsFrom: 0, boundsTo: 32);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_NestedIfInExit_SplitsTheLanesOfEveryPassByTheInnerIf()
    {
        var expected = PerLane(32, static t => (t & 1) == 0, 0x55555555u)
            .Concat(PerLane(32, static t => (t & 1) != 0, 0xAAAAAAAAu))
            .ToArray();
        RunWithinLoopBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchNestedIfInExitKernel(output, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SwitchSectionExitInWhile_ReadsTheLanesOfEveryPass()
    {
        var expected = new uint[64];
        Array.Fill(expected, 0xFFFFFFFFu);
        RunWithinLoopBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchSectionExitWhileKernel(output, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_SwitchSectionExitInGotoLoop_ReadsTheLanesOfEveryPass()
    {
        var expected = new uint[64];
        Array.Fill(expected, 0xFFFFFFFFu);
        RunWithinLoopBounds(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchSwitchSectionExitGotoKernel(output, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_CallBeforeTheExitBranch_StillSplitsTheLanesByPass()
    {
        // The statement before the exit branch can come back to the start of the loop: its lanes are those still in the
        // loop in that pass. The exit reads the lanes of every pass
        var expected = PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => t % 3 != 0, 0xB6DB6DB6u))
            .Concat(PerLane(32, static t => t % 3 == 2, 0x24924924u))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .ToArray();
        RunWithinLoopBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchCallBeforeTheExitBranchKernel(
                output, 100, blockDimX: 32),
            expected, expected, static i => i & 31);
    }

    // Lane b waits for lane a and lane c for lane d, which exit in the same round without calling the ballot. The exit is
    // visible from the next round, as any other arrival is, so both lanes go on together whichever of the exiting lanes
    // the scheduler runs first. A scheduler that showed an exit in its own round gave lane b {b} and lane c {c} when a
    // runs before b and c before d. The managed stack model runs the threads in the order given (the others run lane 0
    // first), so the roles are also given to other lane numbers: the rows (0, 2, 3, 1) put the exiting lane d before the
    // waiting lanes on every path
    [SkippableTheory]
    [InlineData(0, 1, 2, 3, 0, 1, 2, 3)]
    [InlineData(0, 1, 2, 3, 0, 3, 1, 2)]
    [InlineData(0, 1, 2, 3, 3, 2, 1, 0)]
    [InlineData(0, 2, 3, 1, 0, 1, 2, 3)]
    [InlineData(1, 0, 3, 2, 0, 1, 2, 3)]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AfterCollectiveWhoseMaskedLaneExitsWithoutArriving_DoesNotDependOnTheThreadOrder(
        int a, int b, int c, int d, int first, int second, int third, int fourth)
    {
        int[] order = [first, second, third, fourth];
        var classic = new uint[4];
        classic[b] = classic[c] = (1u << b) | (1u << c);
        using (ManagedStackRunner.UseThreadOrder(_ => order))
        {
            RunWithinClassicBounds(4,
                output => WarpActiveMaskDifferentialKernels.LaunchExitWithoutArrivingKernel(
                    output, a, b, c, d, blockDimX: 4),
                classic, static i => i);
        }
    }

    // 31 lanes wait for lane 31 to exit, then 30 for lane 30, and so on: the only progress of a round is an exit, which
    // must run the next round and not report a stall
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Ballot_ChainOfLanesThatExitWhileOthersWait_NeverReportsAStall()
    {
        var expected = new uint[64];
        for (int t = 0; t < 32; t++)
        {
            expected[t] = t == 31 ? 0u : (uint)(31 - t);
            expected[32 + t] = t == 31 ? 0u : (uint)((1UL << (t + 1)) - 1UL);
        }

        RunOnEveryPath(64,
            static output => WarpActiveMaskDifferentialKernels.LaunchExitChainKernel(output, blockDimX: 32),
            expected);
    }

    // The exit comes several rounds after the lane's last collective with the lanes that wait for it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LaneExitsSeveralRoundsAfterItsLastCollective_LeavesItOut() =>
        RunWithinClassicBounds(4,
            static output => WarpActiveMaskDifferentialKernels.LaunchExitLongAfterCollectiveKernel(output, blockDimX: 4),
            [0x7u, 0x7u, 0x7u, 0u], static i => i);

    // The classic masks of GotoLoopThroughConstantForLoopDifferentIterationsKernel, which every kernel of its shape that
    // reads the mask in a device function must stay within on CUDA (slots 3 to 5 hold lanes of other iterations)
    private static uint[] GotoLoopThroughConstantForLoopMasks() =>
        PerLane(32, static _ => true, 0xFFFFFFFFu)
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(32, static t => (t & 3) != 1, 0xDDDDDDDDu))
            .Concat(PerLane(32, static t => (t & 3) is 0 or 3, 0x99999999u))
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
            .Concat(PerLane(32, static t => (t & 3) is 1 or 2, 1u))
            .ToArray();

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughCall_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughCallKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughTwoCalls_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughTwoCallsKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughBallot_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughBallotKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 224,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughStructMember_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughStructMemberKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: PathsWithoutManaged());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughLocalFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughLocalFunctionKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughExportedFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughLibraryKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: PathsWithoutManaged());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughBranchingLoopInCallee_RunsWithinClassicBounds()
    {
        // The callee returns the mask of the last iteration of its own loop: an even lane runs one iteration with the
        // lanes of its call, an odd lane runs a second one with the odd lanes of its call
        var classic = GotoLoopThroughConstantForLoopMasks()
            .Select(static (mask, i) => i >= 224 || (i & 1) == 0 ? mask : mask & 0xAAAAAAAAu)
            .ToArray();
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughBranchingLoopKernel(
                    output, blockDimX: 32),
            classic,
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 224);
    }

    // A loop written in a local function or a lambda keeps the lanes of its own iterations apart (#2449), as the loop of
    // the kernel body does. The CPU paths give a local function or a lambda that reads the mask every lane, so only CUDA
    // is compared, with the classic masks of the same loop in the kernel body

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopInLocalFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsInLocalFunctionKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopInLambda_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsInLambdaKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopInLocalFunctionOfDeviceFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsInLocalFunctionOfDeviceFunctionKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInLocalFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInLocalFunctionKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInLambda_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInLambdaKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInNestedLocalFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInNestedLocalFunctionKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    // The value that the test below expects, from a kernel that splits the lanes by parity in its own body (every path)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInParityBranches_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInParityBranchesKernel(
                output, blockDimX: 32),
            ParityMaskedBreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    private static uint[] ParityMaskedBreakBlockInConstantLoop() =>
        WarpActiveMaskClassicMasks.BreakBlockInConstantLoop()
            .Select(static (mask, i) => mask & ((i & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu))
            .ToArray();

    // Every lane reaches the loop through the same chain of calls, so the classic masks hold
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInMutuallyRecursiveLocalFunctions_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInMutuallyRecursiveLocalFunctionsKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopBoundWrittenAfterLambda_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopBoundWrittenAfterLambdaKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    // The second call of the lambda runs with a bound that differs per lane; the first with the same bound on every lane
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_VariantBoundWrittenInLambdaCalledTwice_MatchesClassic() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchVariantBoundWrittenInLambdaCalledTwiceKernel(
                output, blockDimX: 32),
            Enumerable.Repeat(0xFFFFFFFFu, 128).Concat(WarpActiveMaskClassicMasks.VariantBoundLoop()).ToArray(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 0,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_VariantBoundFieldWrittenAfterLambda_MatchesClassic() =>
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchVariantBoundFieldWrittenAfterLambdaKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.VariantBoundLoop(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 0,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_VariantBoundWrittenThroughRefLocalAfterLambda_MatchesClassic() =>
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchVariantBoundWrittenThroughRefLocalAfterLambdaKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.VariantBoundLoop(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 0,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInLambdaOfExpressionBody_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInLambdaOfExpressionBodyKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInLambdaOfExpressionBodyDeviceFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInLambdaOfExpressionBodyDeviceFunctionKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopLocalFunctionCalledFromLambda_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopInLocalFunctionCalledFromLambdaKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopLocalFunctionOfLambda_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopInLocalFunctionOfLambdaKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopLambdaOfLambda_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopInLambdaOfLambdaKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopLocalFunctionAfterLambdaWrite_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopInLocalFunctionAfterLambdaWriteKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInLambdaOfDeviceFunction_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInConstantLoopInLambdaOfDeviceFunctionKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopLoopInLocalFunctionCalledInLoop_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsLoopInLocalFunctionCalledInLoopKernel(
                output, blockDimX: 32),
            ExpectedForLoopInCallee(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 224,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopLoopInLambdaCalledInLoop_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsLoopInLambdaCalledInLoopKernel(
                output, blockDimX: 32),
            ExpectedForLoopInCallee(),
            static i => i & 31,
            classicBoundsFrom: 0,
            classicBoundsTo: 224,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_UniformLoopInLocalFunction_ReturnsEveryLane() =>
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchUniformLoopInLocalFunctionKernel(
                output, blockDimX: 32),
            PerLane(128, static _ => true, 0xFFFFFFFFu),
            static i => i & 31,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_LocalFunctionWithoutLoop_ReturnsTheLanesOfTheCall() =>
        RunWithinClassicBounds(32,
            static output => WarpActiveMaskDifferentialKernels.LaunchMaskInLocalFunctionWithoutLoopKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 3) == 1, 0x22222222u),
            static i => i & 31,
            paths: CudaPathOnly());

    // What GotoLoopThroughBranchingLoopInCallee expects, for the callee that is a local function or a lambda
    private static uint[] ExpectedForLoopInCallee() =>
        GotoLoopThroughConstantForLoopMasks()
            .Select(static (mask, i) => i >= 224 || (i & 1) == 0 ? mask : mask & 0xAAAAAAAAu)
            .ToArray();

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_ThroughCallsOutsideLoops_ReturnsTheLanesOfTheCall() =>
        RunWithinClassicBounds(128,
            static output => WarpActiveMaskDifferentialKernels.LaunchMaskThroughCallOutsideLoopKernel(
                output, blockDimX: 32),
            PerLane(32, static t => (t & 3) == 1, 0x22222222u)
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static _ => true, 0xFFFFFFFFu))
                .Concat(PerLane(32, static t => (t & 3) == 1, 0x22222222u))
                .ToArray(),
            static i => i & 31);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughLambdaInCallee_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughLambdaKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopThroughLibraryChain_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels.LaunchGotoLoopThroughConstantForLoopDifferentIterationsThroughLibraryChainKernel(
                output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192,
            paths: PathsWithoutManaged());

    // A loop in the body of a macro keeps the lanes of its own iterations apart, as the loop of the kernel body does. The
    // body of a macro runs in place, so the CPU paths give the classic value too and every path is compared

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInForUnrollBody_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInForUnrollBodyKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInGridStrideBody_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(192,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInGridStrideBodyKernel(
                output, blockDimX: 32),
            WarpActiveMaskClassicMasks.BreakBlockInConstantLoop(),
            static i => i & 31,
            classicBoundsFrom: 128,
            classicBoundsTo: 160);

    // Only lane 0 runs the body: every slot it writes holds its own lane, the others stay 0. The CPU paths read the mask of
    // all 32 lanes inside the body of Gpu.SingleThread, so only CUDA is compared
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInConstantLoopInSingleThreadBody_HoldsTheRunningLaneOnly() =>
        RunOnEveryPath<uint>(8,
            static output => WarpActiveMaskDifferentialKernels.LaunchBreakBlockInSingleThreadBodyKernel(
                output, blockDimX: 32),
            [1u, 0u, 0u, 0u, 1u, 1u, 0u, 0u],
            CudaPathOnly());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopThroughConstantForLoopReadInForUnrollBody_RunsWithinClassicBounds() =>
        RunWithinClassicBounds(256,
            static output => WarpActiveMaskDifferentialKernels
                .LaunchGotoLoopThroughConstantForLoopDifferentIterationsInForUnrollBodyKernel(output, blockDimX: 32),
            GotoLoopThroughConstantForLoopMasks(),
            static i => i & 31,
            classicBoundsFrom: 96,
            classicBoundsTo: 192);

    // The goto loop of the kernel body, the goto loop of the SingleThread body and its for loop each keep their own
    // iterations; lane 0 alone runs the inner body and goes once through each. CUDA only, as above
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopsInSingleThreadInForUnrollInGotoLoop_HoldTheRunningLaneOnly() =>
        RunOnEveryPath<uint>(8,
            static output => WarpActiveMaskDifferentialKernels.LaunchForUnrollInSingleThreadInGotoLoopKernel(
                output, blockDimX: 32),
            [1u, 0u, 1u, 1u, 1u, 0u, 0u, 0u],
            CudaPathOnly());
}
