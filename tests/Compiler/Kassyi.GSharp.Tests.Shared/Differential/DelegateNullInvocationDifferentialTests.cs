#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// A call of a null delegate throws <see cref="NullReferenceException"/> on every path, as C# does: the delegate
/// literal <c>null</c> passed to a device function, a local that holds <c>null</c>, and <c>Invoke</c> on it. Each kernel
/// fails on every thread; the oracle is the kernel's own C# body.
/// </summary>
[Category(TestCategory.Differential)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Scenario(TestScenario.SadPath)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class DelegateNullInvocationDifferentialTests
{
    // The null delegate of every form: every thread fails, on every path. The place in the message is read on the native path
    // only (the CUDA error record carries no message text), so a case with a message part has a twin that checks the
    // exception type on CUDA too
    private static DifferentialCase NullCase(string kernel, Action<DiffBuffers, LaunchShape> launch,
        string? file, int? line, string? messagePart, string? suffix = null) =>
        new(DiffKernelNames.Of(typeof(DelegateEmissionDifferentialKernels), kernel, suffix))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0],
            OracleExceptions = OracleExceptionMode.MatchOracle,
            // The null delegate is the null itself, which the release CUDA build carries too: the trap is on the path
            // that only a null delegate takes. A call in a kernel names its place in the site table of the kernel; a call in
            // a device function names it in the message (a device function has no table)
            // (the managed path throws the oracle's exception, which has no place; the CUDA error record carries no message
            // text, so the place of a call in a device function reaches the host on the native path only)
            ExceptionPaths = DiffPaths.CheckedPaths(),
            ExceptionPolicy = new ExceptionPolicy(
                typeof(NullReferenceException),
                messagePart is null ? DiffPath.Native | DiffPath.Cuda : DiffPath.Native)
            {
                SourceFile = file,
                Line = line,
                MessageContains = messagePart,
            },
            Inputs = static (_, _) => new DiffBuffers()
                .In("a", new[] { 1 }, readOnly: true)
                .Out<int>("dst", 1, OutputPolicy.Exact),
            Launch = launch,
            OracleIsLaunch = true,
        };

    internal static readonly DifferentialCase[] s_nullCases =
    [
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullLiteralArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullLiteralArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            "DelegateNullInvocationKernels.cu.cs(12,66)"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullLocalArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullLocalArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            "DelegateNullInvocationKernels.cu.cs(12,66)"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullInvokeLocalKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullInvokeLocalKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            "DelegateNullInvocationKernels.cu.cs",
            49,
            null),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullInvokeMethodKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullInvokeMethodKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            "DelegateNullInvocationKernels.cu.cs",
            62,
            null),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullActionInvokeKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullActionInvokeKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            "DelegateNullInvocationKernels.cu.cs",
            76,
            null),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullStructResultKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullStructResultKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            "DelegateNullInvocationKernels.cu.cs",
            91,
            null),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullDefaultLiteralKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullDefaultLiteralKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            "DelegateReviewKernels.cu.cs",
            57,
            null),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullDefaultExpressionKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullDefaultExpressionKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            "DelegateReviewKernels.cu.cs",
            70,
            null),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullDefaultArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullDefaultArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            "DelegateNullInvocationKernels.cu.cs(12,66)"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullInArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullInArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            "DelegateReviewKernels.cu.cs(87,63)"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullLiteralArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullLiteralArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            null,
            "Type"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullLocalArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullLocalArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            null,
            "Type"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullDefaultArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullDefaultArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            null,
            "Type"),
        NullCase(
            nameof(DelegateEmissionDifferentialKernels.NullInArgumentKernel),
            static (b, s) => DelegateEmissionDifferentialKernels.LaunchNullInArgumentKernel(
                b.Get<int>("a"), b.Get<int>("dst"), 1, gridDimX: s.GridX, blockDimX: s.BlockX),
            null,
            null,
            null,
            "Type"),
    ];

    /// <summary>The names of <see cref="s_nullCases"/>.</summary>
    public static TheoryData<string> NullCaseNames => [.. s_nullCases.Select(static c => c.Name)];

    [SkippableTheory]
    [MemberData(nameof(NullCaseNames))]
    public void Delegate_NullInvoked_ThrowsNullReferenceExceptionOnEveryPath(string caseName) =>
        DifferentialRunner.Run(s_nullCases.Single(c => c.Name == caseName));
}

/// <summary>The null tests of a delegate (<c>== null</c>, <c>!= null</c>, <c>is null</c>, <c>is not null</c>) on every path.</summary>
public class DelegateNullComparisonDifferentialTests
{
    internal static readonly DifferentialCase s_nullComparison = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchNullComparisonKernel,
        ["equals_null", "not_equals_null", "closure_equals_null", "closure_not_equals_null", "is_null", "method_group_is_not_null", "call"]);

    internal static readonly DifferentialCase s_nullForms = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchNullFormsComparisonKernel,
        ["cast_equals", "default_equals", "default_expression_not_equals", "default_expression_equals", "cast_pattern", "default_expression_not_pattern", "cast_left", "cast_not_equals", "call"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_NullTests_MatchTheOracleOnEveryPath() => DifferentialRunner.Run(s_nullComparison);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_NullTestsWrittenWithACastOrDefault_MatchTheOracleOnEveryPath() => DifferentialRunner.Run(s_nullForms);
}
