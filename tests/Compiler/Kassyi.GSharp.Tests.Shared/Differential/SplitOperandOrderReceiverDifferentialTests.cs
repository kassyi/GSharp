#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.GSharp.Core;
using Xunit;
using K = Kassyi.GSharp.Tests.Shared.Differential.SplitOperandOrderReceiverDifferentialKernels;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// The receiver of a location or of a call that C# evaluates before a split point (#991), on the CPU paths and CUDA:
/// the array of an element that the index replaces, the copy of a read-only struct that a method writes, an out
/// declaration that later arguments read. The reference is the C# of each thread with every split replaced by what it
/// returns: a barrier that every thread reaches changes nothing, a shuffle that reads the calling lane returns its own
/// value.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SplitOperandOrderReceiverDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The cases by the name of the test, each a kernel and the C# of one thread of it
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["IndexCallReplacesArray"] = TwoArrays(nameof(K.IndexCallReplacesArrayKernel),
            static (a, b, c) => K.LaunchIndexCallReplacesArrayKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] += 1001),
        ["IndexCallReplacesArrayWithMask"] = TwoArrays(nameof(K.IndexCallReplacesArrayWithMaskKernel),
            static (a, b, c) => K.LaunchIndexCallReplacesArrayWithMaskKernel(a, b, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static (data, _, t) => data[t] += 1001),
        ["IndexAssignsArray"] = TwoArrays(nameof(K.IndexAssignsArrayKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["IndexAssignsArrayWithMask"] = TwoArrays(nameof(K.IndexAssignsArrayWithMaskKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayWithMaskKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["IndexAssignsArrayTransitive"] = TwoArrays(nameof(K.IndexAssignsArrayTransitiveKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayTransitiveKernel(a, b, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["IndexAssignsArrayOfTarget"] = TwoArrays(nameof(K.IndexAssignsArrayOfTargetKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayOfTargetKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["IndexAssignsArrayOfTargetWithMask"] = TwoArrays(nameof(K.IndexAssignsArrayOfTargetWithMaskKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayOfTargetWithMaskKernel(a, b, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["IndexAssignsArrayOfCompound"] = TwoArrays(nameof(K.IndexAssignsArrayOfCompoundKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayOfCompoundKernel(a, b, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static (data, _, t) => data[t] += 5),
        ["IndexAssignsArrayOfCompoundWithMask"] = TwoArrays(nameof(K.IndexAssignsArrayOfCompoundWithMaskKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayOfCompoundWithMaskKernel(a, b, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static (data, _, t) => data[t] += 5),

        // The replacement has one element: the range check of the element reads the array the receiver was, so a check
        // on the replacement fails on the managed path
        ["IndexCallReplacesArrayByAShorterOne"] = TwoArrays(nameof(K.IndexCallReplacesArrayKernel),
            static (a, b, c) => K.LaunchIndexCallReplacesArrayKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] += 1001, replacementLength: 1),
        ["IndexCallReplacesArrayWithMaskByAShorterOne"] = TwoArrays(nameof(K.IndexCallReplacesArrayWithMaskKernel),
            static (a, b, c) => K.LaunchIndexCallReplacesArrayWithMaskKernel(a, b, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static (data, _, t) => data[t] += 1001, replacementLength: 1),
        ["IndexAssignsArrayByAShorterOne"] = TwoArrays(nameof(K.IndexAssignsArrayKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5, replacementLength: 1),
        ["IndexAssignsArrayOfTargetByAShorterOne"] = TwoArrays(nameof(K.IndexAssignsArrayOfTargetKernel),
            static (a, b, c) => K.LaunchIndexAssignsArrayOfTargetKernel(a, b, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5, replacementLength: 1),

        ["PureIndex"] = TwoArrays(nameof(K.PureIndexKernel),
            static (a, _, c) => K.LaunchPureIndexKernel(a, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),
        ["PureIndexWithMask"] = TwoArrays(nameof(K.PureIndexWithMaskKernel),
            static (a, _, c) => K.LaunchPureIndexWithMaskKernel(a, gridDimX: c.GridX, blockDimX: c.BlockX),
            static (data, _, t) => data[t] = 5),

        // 9 is the copy (4 + 5), 500 the variable the argument wrote
        ["CopiedInReceiver"] = Results(nameof(K.CopiedInReceiverKernel),
            static (r, c) => K.LaunchCopiedInReceiverKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 90500),
        ["CopiedInReceiverWithMask"] = Results(nameof(K.CopiedInReceiverWithMaskKernel),
            static (r, c) => K.LaunchCopiedInReceiverWithMaskKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 90500),

        // The method runs on the variable the argument wrote: 500 + 5, both in the result and in the variable
        ["RefReceiver"] = Results(nameof(K.RefReceiverKernel),
            static (r, c) => K.LaunchRefReceiverKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 5050505),
        ["RefReceiverWithMask"] = Results(nameof(K.RefReceiverWithMaskKernel),
            static (r, c) => K.LaunchRefReceiverWithMaskKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 5050505),

        // The readonly method runs on the variable the argument wrote, which it does not write: 500 + 5
        ["ReadonlyMethod"] = Results(nameof(K.ReadonlyMethodKernel),
            static (r, c) => K.LaunchReadonlyMethodKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 5050500),
        ["ReadonlyMethodWithMask"] = Results(nameof(K.ReadonlyMethodWithMaskKernel),
            static (r, c) => K.LaunchReadonlyMethodWithMaskKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX), 5050500),

        // x = 7 is the first argument, x the second
        ["OutDeclarationReadByLaterArguments"] = Results(nameof(K.OutDeclarationReadByLaterArgumentsKernel),
            static (r, c) => K.LaunchOutDeclarationReadByLaterArgumentsKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 707),
        ["OutDeclarationReadByLaterArgumentsWithMask"] = Results(
            nameof(K.OutDeclarationReadByLaterArgumentsWithMaskKernel),
            static (r, c) => K.LaunchOutDeclarationReadByLaterArgumentsWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 707),

        // The earlier operand is read before the call writes it: Pair(0, 3 + 7) = 10, and the lambda adds 2
        ["OutDeclarationNameShadowedByALambdaLocal"] = Results(
            nameof(K.OutDeclarationNameShadowedByALambdaLocalKernel),
            static (r, c) => K.LaunchOutDeclarationNameShadowedByALambdaLocalKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12),
        ["OutDeclarationNameShadowedByALambdaLocalWithMask"] = Results(
            nameof(K.OutDeclarationNameShadowedByALambdaLocalWithMaskKernel),
            static (r, c) => K.LaunchOutDeclarationNameShadowedByALambdaLocalWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12),
        ["OutDeclarationInABranchWithoutBraces"] = Results(
            nameof(K.OutDeclarationInABranchWithoutBracesKernel),
            static (r, c) => K.LaunchOutDeclarationInABranchWithoutBracesKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12),
        ["OutDeclarationInABranchWithoutBracesWithMask"] = Results(
            nameof(K.OutDeclarationInABranchWithoutBracesWithMaskKernel),
            static (r, c) => K.LaunchOutDeclarationInABranchWithoutBracesWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12),
        ["OutDeclarationInABranchBesideALocalOfTheName"] = Results(
            nameof(K.OutDeclarationInABranchBesideALocalOfTheNameKernel),
            static (r, c) => K.LaunchOutDeclarationInABranchBesideALocalOfTheNameKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12),
        ["OutDeclarationInABranchBesideALocalOfTheNameWithMask"] = Results(
            nameof(K.OutDeclarationInABranchBesideALocalOfTheNameWithMaskKernel),
            static (r, c) => K.LaunchOutDeclarationInABranchBesideALocalOfTheNameWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX), 12),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_ReceiverBeforeASplit_IsEvaluatedBeforeTheOperandsAfterIt(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    // A kernel on a data array and another one that the index may replace it with; the reference runs one thread of it.
    // The replacement is as long as the data unless a length is given: with a shorter one the wrong order writes out
    // of range, which only the managed path reports (#718), so the other paths skip those cases
    private static DifferentialCase TwoArrays(string kernel,
        Action<int[], int[], LaunchShape> launch, Action<int[], int[], int> thread, int replacementLength = 0)
    {
        return new DifferentialCase($"{nameof(SplitOperandOrderReceiverDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0, 1],
            SkippedPaths = replacementLength == 0
                ? null
                : new Dictionary<DiffPath, string>
                {
                    [DiffPath.Native] = "#718 (an array element out of range is written past the array on native)",
                    [DiffPath.Cuda] = "#718 (an array element out of range is written past the array on the release CUDA build)",
                },
            Inputs = (rng, shape) => new DiffBuffers()
                .In("data", Small(rng, shape.Rows, 1))
                .In("other", Small(rng, replacementLength == 0 ? shape.Rows : replacementLength, 2)),
            Launch = (buffers, shape) => launch(buffers.Get<int>("data"), buffers.Get<int>("other"), shape),
            Reference = (buffers, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    thread(buffers.Get<int>("data"), buffers.Get<int>("other"), t);
                }
            },
        };
    }

    // A kernel that writes the one value of the C# of each thread to its element of the result
    private static DifferentialCase Results(string kernel, Action<int[], LaunchShape> launch, int expected)
    {
        return new DifferentialCase($"{nameof(SplitOperandOrderReceiverDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) => Array.Fill(buffers.Get<int>("result"), expected, 0, shape.Rows),
        };
    }

    // Small values, so that no sum overflows
    private static int[] Small(DiffRandom rng, int length, int salt) =>
        Enumerable.Range(0, length).Select(i => (rng.Seed * 31 + i * 7 + salt) % 1000).ToArray();
}
