#if GSHARP_BOTH_STACKS
#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;
using Xunit;
using K = Kassyi.GSharp.Tests.Shared.Differential.SplitOperandOrderStackDifferentialKernels;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// The location that a call selects and the span that a call makes, before a split point (#991), on the CPU paths with
/// both barrier models on stacks and on CUDA: C# selects the location, and makes the span, before the operands after
/// it, and the reference or the span lives in a local of the body across the split. The reference is the C# of each
/// thread with every split replaced by what it returns: a barrier that every thread reaches changes nothing, a shuffle
/// that reads the calling lane returns its own value. The log of each thread has one digit per call, in the order the
/// calls ran.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SplitOperandOrderStackDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The cases by the name of the test, each a kernel and the C# of one thread of it
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        // GetFlag (1), Left (2), Right (3): the flag is true
        ["RefCallTarget"] = LogAndResult(nameof(K.RefCallTargetKernel),
            static (l, r, c) => K.LaunchRefCallTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 123, static _ => 1),
        ["RefCallTargetWithMask"] = LogAndResult(nameof(K.RefCallTargetWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 123, static _ => 1),
        ["RefCallTargetTransitive"] = LogAndResult(nameof(K.RefCallTargetTransitiveKernel),
            static (l, r, c) => K.LaunchRefCallTargetTransitiveKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 123, static _ => 1),
        ["RefCallTargetInABranchWithMask"] = LogAndResult(nameof(K.RefCallTargetInABranchWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallTargetInABranchWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 123, static _ => 1),

        // GetHolder (1), ReduceLog (2): the field is 7
        ["RefCallFieldTarget"] = LogAndResult(nameof(K.RefCallFieldTargetKernel),
            static (l, r, c) => K.LaunchRefCallFieldTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 7),
        ["RefCallFieldTargetWithMask"] = LogAndResult(nameof(K.RefCallFieldTargetWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallFieldTargetWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 7),

        // GetHolder (1), LogValue (2): the field is 1000 + 0
        ["RefCallFieldArgument"] = LogAndResult(nameof(K.RefCallFieldArgumentKernel),
            static (l, r, c) => K.LaunchRefCallFieldArgumentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 1000),
        ["RefCallFieldArgumentWithMask"] = LogAndResult(nameof(K.RefCallFieldArgumentWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallFieldArgumentWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 12, static _ => 1000),

        // GetSlot (1), ReduceLog (2): the slot is 0 + 7
        ["RefCallCompoundTarget"] = LogAndResult(nameof(K.RefCallCompoundTargetKernel),
            static (l, r, c) => K.LaunchRefCallCompoundTargetKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 7),
        ["RefCallCompoundTargetWithMask"] = LogAndResult(nameof(K.RefCallCompoundTargetWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallCompoundTargetWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 12, static _ => 7),

        // GetReadOnlySlot (1), LogValue (2): the callee reads the slot, 5, and the second argument, 0
        ["RefReadOnlyCallArgument"] = LogAndResult(nameof(K.RefReadOnlyCallArgumentKernel),
            static (l, r, c) => K.LaunchRefReadOnlyCallArgumentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 50000),
        ["RefReadOnlyCallArgumentWithMask"] = LogAndResult(nameof(K.RefReadOnlyCallArgumentWithMaskKernel),
            static (l, r, c) => K.LaunchRefReadOnlyCallArgumentWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 12, static _ => 50000),

        // The element of thread t gets 1000 + t, and the variable that selected it ends as t + 1
        ["InlineArrayElementArgument"] = ResultOnly(nameof(K.InlineArrayElementArgumentKernel),
            static (r, c) => K.LaunchInlineArrayElementArgumentKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static t => ((1000 + t) * 100) + t + 1),
        ["InlineArrayElementArgumentWithMask"] = ResultOnly(nameof(K.InlineArrayElementArgumentWithMaskKernel),
            static (r, c) => K.LaunchInlineArrayElementArgumentWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static t => ((1000 + t) * 100) + t + 1),

        // A reference returned by a property or an indexer of a struct has no value case here: the native and the CUDA
        // build fail on it with or without a split point (#2590, a ref-returning struct property or indexer reaches
        // the C++ build without a diagnostic). The IR plan and snapshot tests cover the form.

        // AsSpan(1) is {20, 30, 40}, and the shuffle reads the log after Bump wrote it, 1: Slice(1, 1)[0] is 30
        ["SpanReceiverOfASplitArgument"] = SpanResult(nameof(K.SpanReceiverOfASplitArgumentKernel),
            static (d, r, c) => K.LaunchSpanReceiverOfASplitArgumentKernel(d, r, gridDimX: c.GridX,
                blockDimX: c.BlockX)),
        ["SpanReceiverOfASplitArgumentWithMask"] = SpanResult(nameof(K.SpanReceiverOfASplitArgumentWithMaskKernel),
            static (d, r, c) => K.LaunchSpanReceiverOfASplitArgumentWithMaskKernel(d, r, gridDimX: c.GridX,
                blockDimX: c.BlockX)),

        // Bump writes the log, 1, after AsSpan(t - 0) read it: the element is result[t], and the shuffle reads 1
        ["SpanIndexWritesReceiver"] = ResultOnly(nameof(K.SpanIndexWritesReceiverKernel),
            static (r, c) => K.LaunchSpanIndexWritesReceiverKernel(r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 1),
        ["SpanIndexWritesReceiverWithMask"] = ResultOnly(nameof(K.SpanIndexWritesReceiverWithMaskKernel),
            static (r, c) => K.LaunchSpanIndexWritesReceiverWithMaskKernel(r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 1),

        // GetCounter (1), ReduceLog (2): the counter is 7
        ["RefCallReceiver"] = LogAndResult(nameof(K.RefCallReceiverKernel),
            static (l, r, c) => K.LaunchRefCallReceiverKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 7),
        ["RefCallReceiverWithMask"] = LogAndResult(nameof(K.RefCallReceiverWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallReceiverWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 7),

        // GetSlot (1), LogValue (2): the callee reads the slot, 5, and the second argument, 0
        ["RefCallInArgument"] = LogAndResult(nameof(K.RefCallInArgumentKernel),
            static (l, r, c) => K.LaunchRefCallInArgumentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 50000),
        ["RefCallInArgumentWithMask"] = LogAndResult(nameof(K.RefCallInArgumentWithMaskKernel),
            static (l, r, c) => K.LaunchRefCallInArgumentWithMaskKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 12, static _ => 50000),

        // C# calls the indexer on the span variable after the index has assigned it: the element is of the span of the
        // log, which gets the shuffled 5, and the result keeps 0
        ["SpanIndexReassignsSpan"] = LogAndResult(nameof(K.SpanIndexReassignsSpanKernel),
            static (l, r, c) => K.LaunchSpanIndexReassignsSpanKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["SpanIndexReassignsSpanWithMask"] = LogAndResult(nameof(K.SpanIndexReassignsSpanWithMaskKernel),
            static (l, r, c) => K.LaunchSpanIndexReassignsSpanWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 5, static _ => 0),

        // C# passes the span variable that is the receiver of a call by reference, so an argument that assigns it moves
        // the span the call is of: the log gets the 5, and the result keeps 0
        ["SpanReceiverReassignedByArgumentWithMask"] = LogAndResult(nameof(K.SpanReceiverReassignedByArgumentWithMaskKernel),
            static (l, r, c) => K.LaunchSpanReceiverReassignedByArgumentWithMaskKernel(l, r, gridDimX: c.GridX,
                blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            new Dictionary<DiffPath, string>
            {
                [DiffPath.Cuda] = "the CUDA transpiler copies a span variable that is the receiver of a call before the arguments"
            }),

        ["FieldReceiverReassignedByArgumentWithMask"] =
            LogAndResult(nameof(K.FieldReceiverReassignedByArgumentWithMaskKernel),
                static (l, r, c) => K.LaunchFieldReceiverReassignedByArgumentWithMaskKernel(l, r, gridDimX: c.GridX,
                    blockDimX: c.BlockX),
                static _ => 5, static _ => 0,
                new Dictionary<DiffPath, string>
                {
                    [DiffPath.Cuda] = "the CUDA transpiler copies a span that is the receiver of a call before the arguments"
                }),

        ["RefLocalSpanReceiverWrittenByArgumentWithMask"] =
            LogAndResult(nameof(K.RefLocalSpanReceiverWrittenByArgumentWithMaskKernel),
                static (l, r, c) => K.LaunchRefLocalSpanReceiverWrittenByArgumentWithMaskKernel(l, r,
                    gridDimX: c.GridX, blockDimX: c.BlockX),
                static _ => 5, static _ => 0,
                new Dictionary<DiffPath, string>
                {
                    [DiffPath.Cuda] = "the CUDA transpiler copies a span that is the receiver of a call before the arguments"
                }),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_ReferenceOrSpanBeforeASplit_IsEvaluatedBeforeTheOperandsAfterIt(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    // A kernel with the log of each thread and a result: the C# of one thread writes the log and the result of its row
    private static DifferentialCase LogAndResult(string kernel, Action<int[], int[], LaunchShape> launch,
        Func<int, int> log, Func<int, int> result,
        IReadOnlyDictionary<DiffPath, string>? skippedPaths = null)
    {
        return new DifferentialCase($"{nameof(SplitOperandOrderStackDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            SkippedPaths = skippedPaths,
            Inputs = static (_, shape) => new DiffBuffers()
                .Out<int>("log", shape.Rows, OutputPolicy.Exact)
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("log"), buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    buffers.Get<int>("log")[t] = log(t);
                    buffers.Get<int>("result")[t] = result(t);
                }
            },
        };
    }

    // A kernel that writes one value per thread to its element of the result
    private static DifferentialCase ResultOnly(string kernel, Action<int[], LaunchShape> launch, Func<int, int> result)
    {
        return new DifferentialCase($"{nameof(SplitOperandOrderStackDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers().Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) =>
            {
                for (var t = 0; t < shape.Rows; t++)
                {
                    buffers.Get<int>("result")[t] = result(t);
                }
            },
        };
    }

    // A kernel that reads {10, 20, 30, 40} and writes the one value of the C# of each thread, 30
    private static DifferentialCase SpanResult(string kernel, Action<int[], int[], LaunchShape> launch)
    {
        return new DifferentialCase($"{nameof(SplitOperandOrderStackDifferentialKernels)}.{kernel}")
        {
            Shape = s_shape,
            Seeds = [0],
            Inputs = static (_, shape) => new DiffBuffers()
                .In("data", new[] { 10, 20, 30, 40 })
                .Out<int>("result", shape.Rows, OutputPolicy.Exact),
            Launch = (buffers, shape) => launch(buffers.Get<int>("data"), buffers.Get<int>("result"), shape),
            Reference = (buffers, shape) => Array.Fill(buffers.Get<int>("result"), 30, 0, shape.Rows),
        };
    }
}
#endif
