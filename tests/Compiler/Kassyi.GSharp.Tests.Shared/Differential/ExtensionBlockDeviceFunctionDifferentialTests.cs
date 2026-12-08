#nullable enable

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests for static <c>[GpuDeviceFunction]</c> members of C# 14 extension blocks: a kernel that calls them
/// (the overloads of two blocks and of the class around them, a call from a device function, and a member that reaches
/// a barrier) gives the values of the C# oracle on every path.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class ExtensionBlockDeviceFunctionDifferentialTests
{
    private const int Rows = 128;

    internal static readonly DifferentialCase s_staticMembers = DiffCases.Create(
        ExtensionBlockDeviceFunctionDifferentialKernels.LaunchExtensionBlockStaticKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, _) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .Out<int>("r", rows, ExtensionBlockDeviceFunctionDifferentialKernels.Columns, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r");

    internal static readonly DifferentialCase s_bindingMembers = DiffCases.Create(
        ExtensionBlockDeviceFunctionDifferentialKernels.LaunchExtensionBlockBindingKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, _) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .Out<int>("r", rows, ExtensionBlockDeviceFunctionDifferentialKernels.BindingColumns, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r");

    internal static readonly DifferentialCase s_unsafeMembers = DiffCases.Create(
        ExtensionBlockDeviceFunctionDifferentialKernels.LaunchExtensionBlockUnsafeKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, _) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .Out<int>("r", rows, ExtensionBlockDeviceFunctionDifferentialKernels.UnsafeColumns, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r");

    // The oracle cannot run barriers; the reference is ByRefInt(v) = v + 900
    internal static readonly DifferentialCase s_suspendingInArgument = DiffCases.Create(
        ExtensionBlockDeviceFunctionDifferentialKernels.LaunchExtensionBlockSuspendingInKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, _) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .Out<int>("r", rows, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                r[tid] = (xs[tid] & 0x3FF) + 900;
            }
        });

    // The oracle cannot run barriers; the reference is SyncAdd(x) = x + 1
    internal static readonly DifferentialCase s_suspendingMember = DiffCases.Create(
        ExtensionBlockDeviceFunctionDifferentialKernels.LaunchExtensionBlockSuspendingKernel,
        inputs: static (rng, rows) =>
        {
            var (xs, _) = DiffValues.Int32Pairs(rng, rows);
            return new DiffBuffers()
                .In("xs", xs)
                .Out<int>("r", rows, OutputPolicy.Exact);
        },
        shape: LaunchShape.ForRows(Rows, blockX: 64),
        inputName: "xs",
        outputName: "r",
        reference: static (b, _) =>
        {
            var xs = b.Get<int>("xs");
            var r = b.Get<int>("r");
            for (int tid = 0; tid < xs.Length; tid++)
            {
                r[tid] = (xs[tid] & 0x3FF) + 1;
            }
        });

    [SkippableFact]
    public void ExtensionBlockStaticKernel_OverloadsOfBlocksAndClass_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_staticMembers);

    [SkippableFact]
    public void ExtensionBlockBindingKernel_ArgumentsDefaultsAndInVariables_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_bindingMembers);

    [SkippableFact]
    public void ExtensionBlockUnsafeKernel_VariablesPassedToAnInParameter_MatchTheOracleOnEveryPath() =>
        DifferentialRunner.Run(s_unsafeMembers);

    [SkippableFact]
    public void ExtensionBlockSuspendingInKernel_LocalAcrossABarrierPassedToAnInParameter_MatchesTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_suspendingInArgument);

    [SkippableFact]
    public void ExtensionBlockSuspendingKernel_MemberThatReachesABarrier_MatchesTheReferenceOnEveryPath() =>
        DifferentialRunner.Run(s_suspendingMember);
}
