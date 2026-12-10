#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// An anonymous method without a parameter list converts to a delegate type with parameters, as in C#. The oracle is the
/// kernel's own C# body.
/// </summary>
public class DelegateAnonymousMethodDifferentialTests
{
    internal static readonly DifferentialCase s_anonymousMethodWithoutParameterList = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchAnonymousMethodWithoutParameterListKernel,
        ["constant", "two_arguments", "action_count", "ref_parameter_untouched", "wide_result"]);

    internal static readonly DifferentialCase s_anonymousMethodWithoutParameterListDeviceFunction = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchAnonymousMethodWithoutParameterListDeviceFunctionKernel,
        ["value"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void AnonymousMethod_WithoutParameterList_ConvertsToADelegateWithParameters() => DifferentialRunner.Run(s_anonymousMethodWithoutParameterList);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void AnonymousMethod_WithoutParameterListInADeviceFunction_ConvertsToADelegateWithParameters() => DifferentialRunner.Run(s_anonymousMethodWithoutParameterListDeviceFunction);
}
