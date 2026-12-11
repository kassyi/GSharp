#nullable enable
using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Cuda.Differential;

// The forms of a loop in a callable or in the body of a macro that the other tests of this class do not run: where the
// callable is, how its bound is written, how it is called, and which macro bodies nest. Every test expects the same
// masks as the loop written in the body of a kernel (RunAgainstRule)
public partial class WarpActiveMaskNestedCallableCudaTests
{
    // BreakBlockInConstantLoopKernel and its copies. Slots: 0..3 per iteration, 4 the break block, 5 after
    private static uint[] BreakBlockMasks() =>
        PerLane(static _ => true, EveryLane)
            .Concat(PerLane(static t => (t & 3) >= 1, 0xEEEEEEEEu))
            .Concat(PerLane(static t => (t & 3) >= 2, 0xCCCCCCCCu))
            .Concat(PerLane(static t => (t & 3) == 3, 0x88888888u))
            .Concat(Enumerable.Range(0, 32).Select(static t => 0x11111111u << (t & 3)))
            .Concat(PerLane(static _ => true, EveryLane))
            .ToArray();

    // A loop without a break whose lane leaves it after (t & 3) + 1 iterations; slots 0..3 per iteration
    private static uint[] VariantBoundMasks() => BreakBlockMasks().Take(128).ToArray();

    // The goto loop with a loop of the callee that the kernel calls in every read: the callee loops (t & 1) + 1 times
    private static uint[] ExpectedForLoopInCallee() =>
        GotoLoopMasks()
            .Select(static (mask, i) => i >= 224 || (i & 1) == 0 ? mask : mask & 0xAAAAAAAAu)
            .ToArray();

    // The break block (slot 4 of the lanes) may hold a subset of the classic lanes; every other slot is exact
    private const int BreakBlockRuleFrom = 128;
    private const int BreakBlockRuleTo = 160;

    private static void RunBreakBlock(System.Action<uint[]> launch, uint[]? expected = null) =>
        RunAgainstRule(192, launch, expected ?? BreakBlockMasks(), BreakBlockRuleFrom, BreakBlockRuleTo);

    private static void RunGotoLoop(System.Action<uint[]> launch) =>
        RunAgainstRule(256, launch, GotoLoopMasks(), GotoLoopRuleFrom, GotoLoopRuleTo);

    private static void RunExact(int length, System.Action<uint[]> launch, uint[] expected) =>
        RunAgainstRule(length, launch, expected, 0, 0);

    // The loop is in a body that is copied twice: the outer statement holds a return, and so does the inner body
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_ReturnInLoopOfCopiedNestedSyncGridBody_SeparatesTheIterations() =>
        RunAgainstRule(128,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchReturnInLoopInCopiedNestedSyncGridBodyKernel(output, 1, gridDimX: 1, blockDimX: 32),
            Classic(4, static (t, s) => (t & 3) >= s));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInLocalFunctionOfDeviceFunction_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopThroughConstantForLoopDifferentIterationsInLocalFunctionOfDeviceFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInLocalFunction_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInLocalFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInLambda_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInLambdaKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInNestedLocalFunction_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInNestedLocalFunctionKernel(output, blockDimX: 32));

    // Every lane reaches the loop through the same chain of calls, so the classic masks hold
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInMutuallyRecursiveLocalFunctions_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInMutuallyRecursiveLocalFunctionsKernel(output, blockDimX: 32));

    // The value that a kernel expects that splits the lanes by parity in its own body: the loop of the kernel body, written
    // out in each branch
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInParityBranches_SeparatesTheIterations() =>
        RunBreakBlock(
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchBreakBlockInConstantLoopInParityBranchesKernel(output, blockDimX: 32),
            BreakBlockMasks()
                .Select(static (mask, i) => mask & ((i & 1) == 0 ? 0x55555555u : 0xAAAAAAAAu))
                .ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInStaticLocalFunction_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInStaticLocalFunctionKernel(output, blockDimX: 32));

    // The lambda of a StackLinq query over one element per lane
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInStackLinqLambda_SeparatesTheIterations()
    {
        RunAgainstRule(224,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchBreakBlockInConstantLoopInStackLinqLambdaKernel(output, new int[32], blockDimX: 32),
            BreakBlockMasks().Concat(new uint[32]).ToArray(),
            BreakBlockRuleFrom, BreakBlockRuleTo);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInLambdaOfDeviceFunction_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInLambdaOfDeviceFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInLambdaOfExpressionBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInLambdaOfExpressionBodyKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInLambdaOfExpressionBodyDeviceFunction_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopInLambdaOfExpressionBodyDeviceFunctionKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInLoopBoundWrittenAfterLambda_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInConstantLoopBoundWrittenAfterLambdaKernel(output, blockDimX: 32));

    // The second call of the lambda runs with a bound that differs per lane; the first with the same bound on every lane
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_VariantBoundWrittenInLambdaCalledTwice_MatchesTheClassicMasks() =>
        RunExact(256,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchVariantBoundWrittenInLambdaCalledTwiceKernel(output, blockDimX: 32),
            Enumerable.Repeat(EveryLane, 128).Concat(VariantBoundMasks()).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_VariantBoundFieldWrittenAfterLambda_MatchesTheClassicMasks() =>
        RunExact(128,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchVariantBoundFieldWrittenAfterLambdaKernel(output, blockDimX: 32),
            VariantBoundMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_VariantBoundWrittenThroughRefLocalAfterLambda_MatchesTheClassicMasks() =>
        RunExact(128,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchVariantBoundWrittenThroughRefLocalAfterLambdaKernel(output, blockDimX: 32),
            VariantBoundMasks());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInLocalFunctionCalledFromLambda_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInLocalFunctionCalledFromLambdaKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInLocalFunctionOfLambda_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInLocalFunctionOfLambdaKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInLambdaOfLambda_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInLambdaOfLambdaKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInLocalFunctionAfterLambdaWrite_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInLocalFunctionAfterLambdaWriteKernel(output, blockDimX: 32));

    // A loop of the callee that the goto loop of the kernel calls in each read: the callee keys its own iterations, and
    // every read holds the lanes of the same pass of the goto loop and the same iteration of the callee
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInLocalFunctionCalledInGotoLoop_SeparatesTheIterations() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchGotoLoopThroughConstantForLoopDifferentIterationsLoopInLocalFunctionCalledInLoopKernel(output, blockDimX: 32),
            ExpectedForLoopInCallee(), 0, 224);

    // The lanes of another pass of the caller's loop may share the read of a lambda by the language (06_semantics.md), so
    // the per-pass values of this test rest on nvcc, which inlines the lambda at each call: reads of different passes
    // are different instructions. A local function receives the iteration mask of its caller, which holds the pass
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInLambdaCalledInGotoLoop_SeparatesTheIterations() =>
        RunAgainstRule(256,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchGotoLoopThroughConstantForLoopDifferentIterationsLoopInLambdaCalledInLoopKernel(output, blockDimX: 32),
            ExpectedForLoopInCallee(), 0, 224);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_UniformLoopInLocalFunction_ReturnsEveryLane() =>
        RunExact(128,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchUniformLoopInLocalFunctionKernel(output, blockDimX: 32),
            PerLane(static _ => true, EveryLane).Concat(PerLane(static _ => true, EveryLane))
                .Concat(PerLane(static _ => true, EveryLane)).Concat(PerLane(static _ => true, EveryLane)).ToArray());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ActiveMask_LocalFunctionWithoutLoop_ReturnsTheLanesOfTheCall() =>
        RunExact(32,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchMaskInLocalFunctionWithoutLoopKernel(output, blockDimX: 32),
            PerLane(static t => (t & 3) == 1, 0x22222222u));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInForUnrollBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInForUnrollBodyKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInGridStrideBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInGridStrideBodyKernel(output, blockDimX: 32));

    // Only lane 0 runs the body: every slot it writes holds its own lane, the others stay 0
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInSingleThreadBody_HoldsTheRunningLaneOnly() =>
        RunExact(8,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchBreakBlockInSingleThreadBodyKernel(output, blockDimX: 32),
            [1u, 0u, 0u, 0u, 1u, 1u, 0u, 0u]);

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInSyncGridBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32));

    // The goto loop is outside the body of the macro, so the loop keys of the kernel body have to reach the read in it
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopReadInForUnrollBody_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopThroughConstantForLoopDifferentIterationsInForUnrollBodyKernel(output, blockDimX: 32));

    // The goto loop of the kernel body, the goto loop of the SingleThread body and its for loop each keep their own
    // iterations; lane 0 alone runs the inner body and goes once through each
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopsInSingleThreadInForUnrollInGotoLoop_HoldTheRunningLaneOnly() =>
        RunExact(8,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchForUnrollInSingleThreadInGotoLoopKernel(output, blockDimX: 32),
            [1u, 0u, 1u, 1u, 1u, 0u, 0u, 0u]);

    // The read in the goto loop of a ForUnroll body that is itself in a goto loop of the kernel: slot 2 * p + q is read by
    // the lanes of pass p and round q
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInForUnrollBodyInGotoLoop_SeparatesTheIterationsOfBothLoops() =>
        RunAgainstRule(128,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchForUnrollBodyLoopInLoopKernel(output, blockDimX: 32),
            Classic(4, static (t, s) => s switch { 0 => true, 1 => (t & 3) == 2, 2 => (t & 3) == 1, _ => false }));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LoopInSingleThreadInForUnrollInGotoLoop_HoldsTheRunningLaneOnly() =>
        RunExact(4,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchSingleThreadInForUnrollInLoopKernel(output, blockDimX: 32),
            [1u, 0u, 0u, 0u]);

    // The lambda made in the body of a ForUnroll in a goto loop runs where it is called, with the lanes that call it
    // The per-pass values rest on nvcc inlining the lambda at each call, as for LoopInLambdaCalledInGotoLoop: the language
    // lets a lambda read the lanes of other passes
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_LambdaInForUnrollBodyInGotoLoop_HoldsTheLanesOfTheCall() =>
        RunAgainstRule(64,
            static output => WarpActiveMaskNestedCallableCudaKernels
                .LaunchLambdaInForUnrollBodyInLoopKernel(output, blockDimX: 32),
            Classic(2, static (t, s) => s == 0 || (t & 3) == 1));

    // The body of a foreach over an iterator is a copy that the compiler inlines, and its labels are told apart from the
    // labels of the other copies; the goto loop in it counts its passes all the same
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInForUnrollBodyInForEachBody_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInForUnrollBodyInForEachBodyKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInLambdaInForEachBody_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInLambdaInForEachBodyKernel(output, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_GotoLoopInForUnrollBodyOfIterator_SeparatesTheIterations() =>
        RunGotoLoop(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchGotoLoopInForUnrollBodyOfIteratorKernel(output, blockDimX: 32));

    // The break block of a loop in a copied Gpu.SyncGrid body: its read holds the lanes of one iteration, which a copy that
    // lost the key of its loop would not (ReturnInLoopInCopiedNestedSyncGridBody reads only where the lanes still run
    // together)
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockOfWhileInCopiedNestedSyncGridBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockWhileReturnInCopiedNestedSyncGridBodyKernel(output, 1, gridDimX: 1, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockOfForInCopiedNestedSyncGridBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockForReturnInCopiedNestedSyncGridBodyKernel(output, 1, gridDimX: 1, blockDimX: 32));

    // A Gpu.SyncGrid body written as an expression is in the loops around the call, as the block body is
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInWhileOfExpressionSyncGridBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInWhileOfExpressionSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32));

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ActiveMask_BreakBlockInForOfExpressionSyncGridBody_SeparatesTheIterations() =>
        RunBreakBlock(static output => WarpActiveMaskNestedCallableCudaKernels
            .LaunchBreakBlockInForOfExpressionSyncGridBodyKernel(output, gridDimX: 1, blockDimX: 32));
}
