#nullable enable
using System;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>Delegate forms whose value must equal what C# computes on every path. The oracle is the kernel's own C# body.</summary>
public class DelegateReviewDifferentialTests
{
    internal static readonly DifferentialCase s_resultConversion = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchDelegateResultConversionKernel,
        ["half_parameter", "twice_low", "twice_high", "local_low", "local_high", "float_local", "block_local"]);

    internal static readonly DifferentialCase s_forms = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchDelegateFormsKernel,
        ["invoke_call", "none_is_null", "invoke_group", "group_plus_one", "in_lambda", "in_local", "cast_anonymous"]);

    internal static readonly DifferentialCase s_order = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchDelegateOrderKernel,
        ["argument_assigns_delegate", "plain_group", "reassigned_group", "assigned_in_argument"]);

    // A lambda gives the result type of the Invoke of its delegate type: a body of a narrower type is converted to it
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_LambdaBodyNarrowerThanTheResult_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_resultConversion);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Delegate_InvokeMethodGroupInParameterAndCastAnonymousMethod_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_forms);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_AssignedWhileItsCallIsEvaluated_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_order);
}
