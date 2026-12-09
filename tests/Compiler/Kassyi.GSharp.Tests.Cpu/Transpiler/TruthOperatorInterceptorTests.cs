using Kassyi.GSharp.Compiler.Transpiler.Rules;
using Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionInterceptors;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// The call of an implicit <c>operator true</c> wraps a condition that the other interceptors still write as they
/// always did, so its interceptor runs first (<see cref="TranspilerRuleRegistry.ExpressionInterceptors"/>).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class TruthOperatorInterceptorTests
{
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ExpressionInterceptors_TruthOperator_ComesFirst()
    {
        var interceptors = TranspilerRuleRegistry.Default.ExpressionInterceptors;

        Assert.IsType<TruthOperatorInterceptor>(interceptors[0]);
    }
}
