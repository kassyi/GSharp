#if GSHARP_BOTH_STACKS
#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.GSharp.Core;
using Xunit;
using K = Kassyi.GSharp.Tests.Shared.Differential.SplitOperandOrderStackReceiverMatrixKernels;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A span variable that is the receiver of <c>Slice</c> or the target of an indexer, whose argument assigns the span and
/// holds a split point (#991): the call reads the variable after the argument, whatever the root of the access path.
/// The rows are the cells of one table: root (local, ref local, ref parameter, by-value parameter) by path (none, a
/// field, a field of a field) by member by argument. An argument that rebinds a ref local (<c>(r = ref s2).Length</c>)
/// has no row: the native C++ writer emits <c>(r = &amp;s2).length</c>, which MSVC rejects (C2228), so the plan tests
/// cover it. The expected values come from the C# of one thread.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class SplitOperandOrderStackReceiverMatrixDifferentialTests
{
    private const int Rows = 32;

    private static readonly LaunchShape s_shape = LaunchShape.ForRows(Rows, blockX: Rows);

    // The CUDA build copies a span variable receiver before the arguments, which the cells that the span reaches by
    // the root show
    private static readonly Dictionary<DiffPath, string> s_cudaCopiesTheReceiver = new()
    {
        [DiffPath.Cuda] = "#2733 (CUDA copies a span variable receiver before the arguments)"
    };

    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        ["LocalVarSliceThrough"] = LogAndResult(nameof(K.LocalVarSliceThroughKernel),
            static (l, r, c) => K.LaunchLocalVarSliceThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["LocalVarIndexThrough"] = LogAndResult(nameof(K.LocalVarIndexThroughKernel),
            static (l, r, c) => K.LaunchLocalVarIndexThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["LocalVarIndexValueThrough"] = LogAndResult(nameof(K.LocalVarIndexValueThroughKernel),
            static (l, r, c) => K.LaunchLocalVarIndexValueThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["LocalFieldSliceThrough"] = LogAndResult(nameof(K.LocalFieldSliceThroughKernel),
            static (l, r, c) => K.LaunchLocalFieldSliceThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["LocalFieldIndexThrough"] = LogAndResult(nameof(K.LocalFieldIndexThroughKernel),
            static (l, r, c) => K.LaunchLocalFieldIndexThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["LocalFieldIndexValueThrough"] = LogAndResult(nameof(K.LocalFieldIndexValueThroughKernel),
            static (l, r, c) => K.LaunchLocalFieldIndexValueThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["LocalNestedSliceThrough"] = LogAndResult(nameof(K.LocalNestedSliceThroughKernel),
            static (l, r, c) => K.LaunchLocalNestedSliceThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["LocalNestedIndexThrough"] = LogAndResult(nameof(K.LocalNestedIndexThroughKernel),
            static (l, r, c) => K.LaunchLocalNestedIndexThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["LocalNestedIndexValueThrough"] = LogAndResult(nameof(K.LocalNestedIndexValueThroughKernel),
            static (l, r, c) => K.LaunchLocalNestedIndexValueThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalVarSliceThrough"] = LogAndResult(nameof(K.RefLocalVarSliceThroughKernel),
            static (l, r, c) => K.LaunchRefLocalVarSliceThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["RefLocalVarSliceReferent"] = LogAndResult(nameof(K.RefLocalVarSliceReferentKernel),
            static (l, r, c) => K.LaunchRefLocalVarSliceReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["RefLocalVarIndexThrough"] = LogAndResult(nameof(K.RefLocalVarIndexThroughKernel),
            static (l, r, c) => K.LaunchRefLocalVarIndexThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalVarIndexReferent"] = LogAndResult(nameof(K.RefLocalVarIndexReferentKernel),
            static (l, r, c) => K.LaunchRefLocalVarIndexReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalVarIndexValueThrough"] = LogAndResult(nameof(K.RefLocalVarIndexValueThroughKernel),
            static (l, r, c) => K.LaunchRefLocalVarIndexValueThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalVarIndexValueReferent"] = LogAndResult(nameof(K.RefLocalVarIndexValueReferentKernel),
            static (l, r, c) => K.LaunchRefLocalVarIndexValueReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalFieldSliceThrough"] = LogAndResult(nameof(K.RefLocalFieldSliceThroughKernel),
            static (l, r, c) => K.LaunchRefLocalFieldSliceThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["RefLocalFieldSliceReferent"] = LogAndResult(nameof(K.RefLocalFieldSliceReferentKernel),
            static (l, r, c) => K.LaunchRefLocalFieldSliceReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["RefLocalFieldIndexThrough"] = LogAndResult(nameof(K.RefLocalFieldIndexThroughKernel),
            static (l, r, c) => K.LaunchRefLocalFieldIndexThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalFieldIndexReferent"] = LogAndResult(nameof(K.RefLocalFieldIndexReferentKernel),
            static (l, r, c) => K.LaunchRefLocalFieldIndexReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalFieldIndexValueThrough"] = LogAndResult(nameof(K.RefLocalFieldIndexValueThroughKernel),
            static (l, r, c) => K.LaunchRefLocalFieldIndexValueThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalFieldIndexValueReferent"] = LogAndResult(nameof(K.RefLocalFieldIndexValueReferentKernel),
            static (l, r, c) => K.LaunchRefLocalFieldIndexValueReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalNestedSliceThrough"] = LogAndResult(nameof(K.RefLocalNestedSliceThroughKernel),
            static (l, r, c) => K.LaunchRefLocalNestedSliceThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["RefLocalNestedSliceReferent"] = LogAndResult(nameof(K.RefLocalNestedSliceReferentKernel),
            static (l, r, c) => K.LaunchRefLocalNestedSliceReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0,
            s_cudaCopiesTheReceiver),
        ["RefLocalNestedIndexThrough"] = LogAndResult(nameof(K.RefLocalNestedIndexThroughKernel),
            static (l, r, c) => K.LaunchRefLocalNestedIndexThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalNestedIndexReferent"] = LogAndResult(nameof(K.RefLocalNestedIndexReferentKernel),
            static (l, r, c) => K.LaunchRefLocalNestedIndexReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalNestedIndexValueThrough"] = LogAndResult(nameof(K.RefLocalNestedIndexValueThroughKernel),
            static (l, r, c) => K.LaunchRefLocalNestedIndexValueThroughKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["RefLocalNestedIndexValueReferent"] = LogAndResult(nameof(K.RefLocalNestedIndexValueReferentKernel),
            static (l, r, c) => K.LaunchRefLocalNestedIndexValueReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["InParamVarIndexReferent"] = LogAndResult(nameof(K.InParamVarIndexReferentKernel),
            static (l, r, c) => K.LaunchInParamVarIndexReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["InParamVarIndexValueReferent"] = LogAndResult(nameof(K.InParamVarIndexValueReferentKernel),
            static (l, r, c) => K.LaunchInParamVarIndexValueReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["InParamFieldIndexReferent"] = LogAndResult(nameof(K.InParamFieldIndexReferentKernel),
            static (l, r, c) => K.LaunchInParamFieldIndexReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["InParamFieldIndexValueReferent"] = LogAndResult(nameof(K.InParamFieldIndexValueReferentKernel),
            static (l, r, c) => K.LaunchInParamFieldIndexValueReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["InParamNestedIndexReferent"] = LogAndResult(nameof(K.InParamNestedIndexReferentKernel),
            static (l, r, c) => K.LaunchInParamNestedIndexReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
        ["InParamNestedIndexValueReferent"] = LogAndResult(nameof(K.InParamNestedIndexValueReferentKernel),
            static (l, r, c) => K.LaunchInParamNestedIndexValueReferentKernel(l, r, gridDimX: c.GridX, blockDimX: c.BlockX),
            static _ => 5, static _ => 0),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CaseNames))]
    public void Kernel_SpanReceiverOfASplitArgument_IsReadAfterTheArgument(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    // A kernel with the log of each thread and a result: the C# of one thread writes the log and the result of its row
    private static DifferentialCase LogAndResult(string kernel, Action<int[], int[], LaunchShape> launch,
        Func<int, int> log, Func<int, int> result, IReadOnlyDictionary<DiffPath, string>? skippedPaths = null)
    {
        return new DifferentialCase($"{nameof(SplitOperandOrderStackReceiverMatrixKernels)}.{kernel}")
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
}
#endif
