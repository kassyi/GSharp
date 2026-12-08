#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>A delegate is a parameter of a device function. The oracle is the kernel's own C# body.</summary>
public class DelegateParameterDifferentialTests
{
    internal static readonly DifferentialCase s_delegateParameter = DelegateDifferentialCases.Case(
        DelegateEmissionDifferentialKernels.LaunchDelegateParameterKernel,
        ["lambda", "method_group", "local_delegate_twice", "action", "wide_result", "own_delegate", "mixed"]);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Delegate_AsDeviceFunctionParameter_MatchesTheOracleOnEveryPath() => DifferentialRunner.Run(s_delegateParameter);
}
