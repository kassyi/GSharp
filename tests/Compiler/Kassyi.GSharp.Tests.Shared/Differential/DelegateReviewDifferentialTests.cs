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
        ["argument_assigns_delegate", "plain_group", "reassigned_group", "assigned_in_argument", "spilled_arguments", "invoke_spilled_arguments", "assigned_by_local_function", "assigned_after_local_function"]);

    internal static readonly DifferentialCase s_staticMethodValues = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchStaticMethodValuesKernel,
        ["choice_before", "choice_reassigned", "extension_first", "extension_reassigned"]);

    internal static readonly DifferentialCase s_parameterType = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchLambdaParameterTypeKernel,
        ["local_float", "parameter_float", "local_long", "local_int"]);

    internal static readonly DifferentialCase s_inArgumentValue = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchInArgumentValueKernel,
        ["read_after_change", "after_call"]);

    internal static readonly DifferentialCase s_propertyCall = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchDelegatePropertyCallKernel,
        ["property", "property_named_invoke", "holder_field"]);

    internal static readonly DifferentialCase s_stringParameter = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchStringParameterDelegateKernel,
        ["own_delegate", "func", "device_function"]);

    internal static readonly DifferentialCase s_outerClosureCopy = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchOuterClosureCopyKernel,
        ["copy", "copy_of_invoke"]);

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

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_StaticMethodChoiceAndExtensionGroupReassigned_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_staticMethodValues);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_LambdaParameterWithoutAType_TakesTheTypeOfTheDelegate() => DifferentialRunner.Run(s_parameterType);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_InArgumentWrittenAsAnAssignment_IsTheValueOfTheAssignment() => DifferentialRunner.Run(s_inArgumentValue);

    // s.F(v) of a property that holds a delegate calls the delegate the property gives, not s
    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_CalledThroughAProperty_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_propertyCall);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Delegate_LambdaParameterOfTypeStringWithoutAType_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_stringParameter);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Delegate_LambdaReturningACopyOfAnOuterClosure_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_outerClosureCopy);
}
