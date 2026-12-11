#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.GSharp.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.GSharp.Tests.Cuda.Differential;

/// <summary>
/// <c>Warp.ActiveMask()</c> in a loop written inside a local function or a lambda holds only the lanes of the same
/// iteration of that loop on CUDA, as it does in the body of a kernel (semantics 6.5). The CUDA value must hold the
/// calling lane and no lane outside the classic value. The CPU paths are not run here: the state machine does not
/// suspend inside a local function or a lambda, so it returns the whole warp there, and the stack model does not insert
/// the reconvergence regions of a loop or a goto written in one (#2279 (Warp.ActiveMask() inside a local function called
/// in a branch returns the wrong mask on the CPU paths)).
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public partial class WarpActiveMaskNestedCallableCudaTests
{
    private const uint EveryLane = 0xFFFFFFFFu;

    // Runs the launch on CUDA. It gives, in [ruleFrom, ruleTo), a value that holds the calling lane and lies within the
    // classic one (0 where the classic value is 0), and exactly the classic value elsewhere
    private static void RunAgainstRule(int outputLength, Action<uint[]> launch, uint[] classic,
        int ruleFrom = 0, int ruleTo = int.MaxValue)
    {
        // Every entry reports its own result, so that a run shows all the entries that differ and not only the first one
        var failures = new List<string>();
        foreach (var path in DiffPaths.Available)
        {
            path.Preflight?.Invoke();
            var output = new uint[outputLength];
            path.Run(() => launch(output));
            for (int i = 0; i < outputLength; i++)
            {
                if (i < ruleFrom || i >= ruleTo)
                {
                    if (classic[i] != output[i])
                    {
                        failures.Add($"{path.Name}: entry {i} is 0x{output[i]:X8}, not exactly 0x{classic[i]:X8}");
                    }

                    continue;
                }

                var own = 1u << (i & 31);
                var within = classic[i] == 0u ? output[i] == 0u : (output[i] & own) != 0u && (output[i] & ~classic[i]) == 0u;
                if (!within)
                {
                    failures.Add($"{path.Name}: entry {i} is 0x{output[i]:X8}, not within 0x{classic[i]:X8} with lane {i & 31}");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    // The classic value of every slot: for the lanes that execute the slot, the set of those lanes, and 0 for the others.
    // The entry of lane t in slot s is t + 32 * s
    private static uint[] Classic(int slots, Func<int, int, bool> executes)
    {
        var result = new uint[32 * slots];
        for (int s = 0; s < slots; s++)
        {
            uint lanes = 0u;
            for (int u = 0; u < 32; u++)
            {
                lanes |= executes(u, s) ? 1u << u : 0u;
            }

            for (int t = 0; t < 32; t++)
            {
                result[t + 32 * s] = executes(t, s) ? lanes : 0u;
            }
        }

        return result;
    }

    private static uint[] PerLane(Func<int, bool> select, uint value) =>
        Enumerable.Range(0, 32).Select(t => select(t) ? value : 0u).ToArray();

    // The classic masks of the goto loop through a constant-trip-count for loop (8 slots of 32 lanes): the header per
    // pass, the body per pass and iteration, the code after the loop, and the pass count p
    private static uint[] GotoLoopMasks() =>
        PerLane(static _ => true, EveryLane)
            .Concat(PerLane(static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(static t => (t & 3) != 1, 0xDDDDDDDDu))
            .Concat(PerLane(static t => (t & 3) is 0 or 3, 0x99999999u))
            .Concat(PerLane(static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(static t => (t & 3) is 1 or 2, 0x66666666u))
            .Concat(PerLane(static _ => true, EveryLane))
            .Concat(PerLane(static t => (t & 3) is 1 or 2, 1u))
            .ToArray();

    // Slots 0..3: the lanes with (t & 3) >= i run iteration i; slot 4: the lanes that break in the same iteration
    private static uint[] BreakLoopMasks() =>
        Classic(4, static (t, s) => (t & 3) >= s)
            .Concat(Enumerable.Range(0, 32).Select(static t => 0x11111111u << (t & 3)))
            .ToArray();

    // The slots 1 to 5 of the goto loop hold the header of the second pass and the lanes of one iteration of the for loop:
    // the lanes may reach them one by one, so any subset that holds the calling lane is a valid value. The slots 0, 6 and 7
    // are read by every lane together and must be exact
    private const int GotoLoopRuleFrom = 32;
    private const int GotoLoopRuleTo = 192;

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInsideLocalFunction_SeparatesTheIterations() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLoopInsideLocalFunctionKernel(output, blockDimX: 32),
            GotoLoopMasks(), GotoLoopRuleFrom, GotoLoopRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInsideLambda_SeparatesTheIterations() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLoopInsideLambdaKernel(output, blockDimX: 32),
            GotoLoopMasks(), GotoLoopRuleFrom, GotoLoopRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInGridStrideLoopBody_SeparatesTheIterations() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchGotoLoopInGridStrideBodyKernel(output, blockDimX: 32),
            GotoLoopMasks(), GotoLoopRuleFrom, GotoLoopRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInForUnrollBody_SeparatesTheIterations() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchGotoLoopInForUnrollBodyKernel(output, blockDimX: 32),
            GotoLoopMasks(), GotoLoopRuleFrom, GotoLoopRuleTo);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInNestedSyncGridBody_SeparatesTheIterations() =>
        RunAgainstRule(160,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchBreakLoopInNestedSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32),
            Classic(5, static (t, s) => s == 4 || (t & 3) >= s));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReturnInLoopOfSyncGridBody_SeparatesTheIterations() =>
        RunAgainstRule(128,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchReturnInLoopInSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32),
            Classic(4, static (t, s) => (t & 3) >= s));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakLoopInLocalFunction_SeparatesTheIterations() =>
        RunAgainstRule(160,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchBreakLoopInLocalFunctionKernel(output, blockDimX: 32),
            BreakLoopMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakLoopInLambda_SeparatesTheIterations() =>
        RunAgainstRule(160,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchBreakLoopInLambdaKernel(output, blockDimX: 32),
            BreakLoopMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LocalFunctionCalledInTwoRounds_CountsTheIterationsOfEachCall() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLocalFunctionCalledInTwoRoundsKernel(output, blockDimX: 32),
            Classic(8, static (t, s) => (s < 4 || (t & 1) == 1) && (t & 3) >= (s & 3)));

    // The even lanes step the variable of the loop in a lambda: it no longer counts their iterations
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopVariableSteppedByLambda_CountsIterationsNotValues() =>
        RunAgainstRule(192,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLoopVariableSteppedByLambdaKernel(output, blockDimX: 32),
            Classic(6, static (t, s) => (t & 1) == 1 || s < 3));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopVariableSteppedByLambdaInLocalFunction_CountsIterationsNotValues() =>
        RunAgainstRule(192,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLoopVariableSteppedByLambdaInLocalFunctionKernel(output, blockDimX: 32),
            Classic(6, static (t, s) => (t & 1) == 1 || s < 3));

    // The last iteration of a lane runs with the lanes whose own loops are at least as long
    private static uint[] LastIterationMasks() =>
        Enumerable.Range(0, 32).Select(static t =>
        {
            uint lanes = 0u;
            for (int u = 0; u < 32; u++)
            {
                lanes |= (u & 3) >= (t & 3) ? 1u << u : 0u;
            }

            return lanes;
        }).ToArray();

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInLambdaOfExpressionBodiedFunction_SeparatesTheIterations() =>
        RunAgainstRule(32,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchLoopInLambdaOfExpressionBodiedFunctionKernel(output, blockDimX: 32),
            LastIterationMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInSyncGridBodyOfDeviceFunction_SeparatesTheIterations() =>
        RunAgainstRule(128,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchBreakLoopInSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32),
            Classic(4, static (t, s) => (t & 3) >= s));

    // The unscoped overload is not narrowed by the iteration: CUDA gives any set of lanes that holds the calling lane, up to
    // the whole warp where the lane reads
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_AnyIterationInLoop_IsNotNarrowedByTheIteration()
    {
        var classic = Classic(4, static (t, s) => (t & 3) >= s);
        var upper = classic.Select(static v => v != 0u ? EveryLane : 0u).ToArray();
        WarpActiveMaskDifferentialTests.RunWithinLoopBounds(128,
            static output => WarpActiveMaskNestedCallableCudaKernels.LaunchAnyIterationInLoopKernel(output, blockDimX: 32),
            classic,
            upper,
            static i => i & 31);
    }
}
