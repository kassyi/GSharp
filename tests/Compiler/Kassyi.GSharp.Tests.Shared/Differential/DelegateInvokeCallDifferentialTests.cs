#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary><c>delegate.Invoke(x)</c> is the call <c>delegate(x)</c>. The oracle is the kernel's own C# body.</summary>
public class DelegateInvokeCallDifferentialTests
{
    internal static readonly DifferentialCase s_invokeCall = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchInvokeCallKernel,
        ["method_group", "action", "func", "parenthesized_receiver"]);

    internal static readonly DifferentialCase s_invokeCallDeviceFunction = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchInvokeCallDeviceFunctionKernel,
        ["value"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Delegate_InvokeCall_IsTheCallOfTheDelegate() => DifferentialRunner.Run(s_invokeCall);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Delegate_InvokeCallInADeviceFunction_IsTheCallOfTheDelegate() => DifferentialRunner.Run(s_invokeCallDeviceFunction);
}
