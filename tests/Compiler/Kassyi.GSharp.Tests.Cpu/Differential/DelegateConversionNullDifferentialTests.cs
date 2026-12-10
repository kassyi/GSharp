#nullable enable
using System;
using System.Linq;
using Kassyi.GSharp.Tests.Shared.Differential;
using Xunit;

namespace Kassyi.GSharp.Tests.Cpu.Differential;

/// <summary>
/// The delegate of a user-defined conversion is checked for null at its call: the operator may return null whatever its
/// operand is, so the call throws <see cref="NullReferenceException"/> at its place on every CPU path, as C# does. The
/// oracle is the kernel's own C# body.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Scenario(TestScenario.SadPath)]
public sealed class DelegateConversionNullDifferentialTests
{
    private static DifferentialCase NullCase(string kernel, Action<DiffBuffers, LaunchShape> launch, int line) =>
        new(DiffKernelNames.Of(typeof(DelegateConversionNullKernels), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0],
            OracleExceptions = OracleExceptionMode.MatchOracle,
            ExceptionPaths = DiffPaths.CheckedPaths(),
            ExceptionPolicy = new ExceptionPolicy(typeof(NullReferenceException), DiffPath.Native)
            {
                SourceFile = "DelegateConversionNullKernels.cu.cs",
                Line = line,
            },
            Inputs = static (_, _) => new DiffBuffers()
                .In("a", new[] { 1 }, readOnly: true)
                .Out<int>("dst", 1, OutputPolicy.Exact),
            Launch = launch,
            OracleIsLaunch = true,
        };

    internal static readonly DifferentialCase[] s_cases =
    [
        NullCase(
            nameof(DelegateConversionNullKernels.NullExplicitConversionKernel),
            static (b, s) => DelegateConversionNullKernels.LaunchNullExplicitConversionKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            26),
        NullCase(
            nameof(DelegateConversionNullKernels.NullImplicitConversionKernel),
            static (b, s) => DelegateConversionNullKernels.LaunchNullImplicitConversionKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            39),
    ];

    /// <summary>The names of <see cref="s_cases"/>.</summary>
    public static TheoryData<string> CaseNames => [.. s_cases.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void Delegate_OfAUserDefinedConversionThatGivesNull_ThrowsNullReferenceExceptionAtTheCall(string caseName) =>
        DifferentialRunner.Run(s_cases.Single(c => c.Name == caseName));
}
