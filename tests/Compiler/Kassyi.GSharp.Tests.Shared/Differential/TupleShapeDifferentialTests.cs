#nullable enable
using System;
using System.Linq;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Tuple shapes that share their flattened element types, the arities whose innermost <c>Rest</c> holds one element,
/// two constructions of one generic tuple in one module, small elements, and tuples inside other forms (a
/// <c>Nullable</c>, a span, a local, shared memory, the auto result, a StackLinq query) give the C# values on every
/// path. The oracle is C#: each expectation is what the kernel's body computes.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class TupleShapeDifferentialTests
{
    private static DiffPathRunner[] Paths()
    {
        var paths = DiffPaths.Available.ToArray();
        Skip.If(paths.Length == 0, "No path of this build runs this launch");
        return paths;
    }

    // ((int, int), int, int) and ((int, int, int), int), (int, (int, int), int) and (int, (int, int, int)) flatten to the
    // same element types; each shape keeps its own shadow and its own values
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Nested_ShapesWithTheSameFlatElements_EachReadsItsOwnElements()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var firstPair = new int[4];
            var firstTriple = new int[4];
            var middlePair = new int[4];
            var lastTriple = new int[4];
            path.Run(() => TupleShapeDifferentialKernels.LaunchNestedFirstPairKernel(((1, 2), 3, 4), firstPair, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchNestedFirstTripleKernel(((5, 6, 7), 8), firstTriple, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchNestedMiddlePairKernel((9, (10, 11), 12), middlePair, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchNestedLastTripleKernel((13, (14, 15, 16)), lastTriple, blockDimX: 1));
            Assert.Equal([1, 2, 3, 4], firstPair);
            Assert.Equal([5, 6, 7, 8], firstTriple);
            Assert.Equal([9, 10, 11, 12], middlePair);
            Assert.Equal([13, 14, 15, 16], lastTriple);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Arity_EightFifteenSixteenElements_ReadsTheElementsInRest()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var eight = new int[3];
            var fifteen = new int[3];
            var sixteen = new int[3];
            path.Run(() => TupleShapeDifferentialKernels.LaunchEightKernel((1, 2, 3, 4, 5, 6, 7, 8), eight, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchFifteenKernel(
                (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15), fifteen, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchSixteenKernel(
                (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16), sixteen, blockDimX: 1));
            Assert.Equal([1, 7, 8], eight);
            Assert.Equal([8, 14, 15], fifteen);
            Assert.Equal([8, 15, 16], sixteen);
        }
    }

    // (int, int) and (int, (int, int)) are two constructions of ValueTuple<T1, T2>; neither shadow is dropped
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Pair_AndPairOfPairInOneModule_BothRead()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var pair = new int[1];
            var pairOfPair = new int[1];
            path.Run(() => TupleShapeDifferentialKernels.LaunchPairKernel((5, 2), pair, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchPairOfPairKernel((1, (2, 3)), pairOfPair, blockDimX: 1));
            Assert.Equal(3, pair[0]);
            Assert.Equal(321, pairOfPair[0]);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SmallElements_BoolCharInt_ReadsEachElement()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new int[3];
            path.Run(() => TupleShapeDifferentialKernels.LaunchSmallElementsKernel((true, 'Z', -9), o, blockDimX: 1));
            Assert.Equal([1, 'Z', -9], o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NullableTuple_ValueAndNull_ReadsAsCSharp()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var withValue = new int[1];
            var withoutValue = new int[1];
            path.Run(() => TupleShapeDifferentialKernels.LaunchNullableTupleKernel((3, 4), withValue, blockDimX: 1));
            path.Run(() => TupleShapeDifferentialKernels.LaunchNullableTupleKernel(null, withoutValue, blockDimX: 1));
            Assert.Equal(34, withValue[0]);
            Assert.Equal(-1, withoutValue[0]);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SpanOfTuples_ElementsWritten_CallerArrayGetsTheWrites()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            (int A, int B)[] items = [(1, 2), (3, 4)];
            path.Run(() => TupleShapeDifferentialKernels.LaunchSpanTupleKernel(items.AsSpan(), blockDimX: 2));
            Assert.Equal([(3, 2), (7, 4)], items);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void TupleLocal_CopyWritten_ParameterUnchanged()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var o = new int[2];
            path.Run(() => TupleShapeDifferentialKernels.LaunchTupleLocalKernel((5, 6), o, blockDimX: 1));
            Assert.Equal([10, 5], o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SharedMemory_TupleElements_ReadAcrossThreads()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            var values = Enumerable.Range(0, 32).ToArray();
            var o = new int[32];
            path.Run(() => TupleShapeDifferentialKernels.LaunchSharedTupleKernel(values, o, blockDimX: 32));
            Assert.Equal(Enumerable.Range(0, 32).Select(static i => (31 - i) + (31 - i) * (31 - i)), o);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReturnTuple_AutoResult_OneTuplePerThread()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            (int, int)[] results = [];
            path.Run(() => results = TupleShapeDifferentialKernels.LaunchReturnTupleKernel(10, blockDimX: 4));
            Assert.Equal([(10, -10), (11, -10), (12, -10), (13, -10)], results);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StackLinq_SumOverTuples_MatchesCSharp()
    {
        foreach (var path in Paths())
        {
            path.Preflight?.Invoke();
            (int A, int B)[] items = [(1, 2), (3, 4)];
            var o = new int[1];
            path.Run(() => TupleShapeDifferentialKernels.LaunchStackLinqTupleKernel(items, o, blockDimX: 1));
            Assert.Equal(14, o[0]);
        }
    }
}
