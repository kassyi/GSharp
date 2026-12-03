using Kassyi.GSharp.Compiler.Analysis;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Building;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies which conversions <see cref="IrEffectDifferences"/> takes as "an implicit user-defined conversion throws at
/// its operand" when the IR finds a throw the syntax walk does not: the user-defined conversion, alone or under the
/// implicit wrap into a <c>Nullable</c> of its type, and no other conversion.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class IrEffectDifferencesTests
{
    private const string UserDefinedReason =
        IrClassificationEquivalence.KnownPrefix + "an implicit user-defined conversion throws at its operand";

    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Ir/NullableWrapConversionCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("UserDefinedWrap")]
    [InlineData("UserDefinedAlone")]
    public void Reason_UserDefinedConversionThatThrowsOnlyInTheIr_IsKnown(string method) =>
        Assert.Equal(UserDefinedReason, ReasonOfExtraThrow(method));

    // A Nullable wrap of a conversion without an operator is not the user-defined difference
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Reason_NumericConversionWrappedIntoANullable_IsNotTheUserDefinedReason() =>
        Assert.Null(ReasonOfExtraThrow("NumericWrap"));

    // The reason of the assigned value when the IR finds a throw that the syntax walk does not
    private static string? ReasonOfExtraThrow(string methodName)
    {
        var method = s_compilation.GetTypeByMetadataName("NullableWraps.Cases")
            ?.GetMembers(methodName)
            .OfType<IMethodSymbol>()
            .Single();
        Assert.NotNull(method);
        var declaration = method.DeclaringSyntaxReferences.Single().GetSyntax();
        var model = s_compilation.GetSemanticModel(declaration.SyntaxTree);
        var assignment = declaration.DescendantNodes().OfType<AssignmentExpressionSyntax>().Single();
        var operation = model.GetOperation(assignment) as ISimpleAssignmentOperation;
        Assert.NotNull(operation);
        var value = IrExpressionBuilder.Build(operation.Value, IrCategory.Value,
            new IrBuildContext(s_compilation, method, declaration, default));
        Assert.IsType<IrConversion>(value);
        return IrEffectDifferences.Reason(value, IrEffectDifferences.More, new ExpressionEffects(default, default),
            new ExpressionEffects(default, default, mayThrow: true), s_compilation);
    }
}
