#nullable enable
using Kassyi.GSharp.Compiler.Lowering;

namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// Verifies which expressions <see cref="ExpressionTraps"/> says may raise a run-time error (#1275 (A fused StackLinq
/// Skip after Select skips the selector calls, so an exception C# throws is lost), #1786 (a throwing check in a later
/// operand runs before an earlier call on MSVC)).
/// </summary>
[Category(TestCategory.Compiler)]
public class ExpressionTrapsTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/ExpressionTrapCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Arithmetic")]
    [InlineData("ConstantDivisor")]
    [InlineData("ConstantLongDivisor")]
    [InlineData("FloatDivision")]
    [InlineData("FloatMath")]
    [InlineData("Conversion")]
    [InlineData("Choice")]
    [InlineData("Field")]
    [InlineData("SpanLength")]
    [InlineData("Increment")]
    [InlineData("Assignment")]
    [InlineData("CompoundAddition")]
    [InlineData("Lambda")]
    [InlineData("CallOfFunctionThatCannotThrow")]
    [InlineData("LiteralLength")]
    public void MayTrap_TrapFreeExpression_IsFalse(string name) =>
        Assert.False(MayTrap(name));

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("VariableDivisor")]
    [InlineData("VariableRemainder")]
    [InlineData("MinusOneDivisor")]
    [InlineData("ComputedDivisor")]
    [InlineData("Element")]
    [InlineData("CheckedAdd")]
    [InlineData("CheckedConversion")]
    [InlineData("Call")]
    [InlineData("IntegerMath")]
    [InlineData("ComputedProperty")]
    [InlineData("Throw")]
    [InlineData("Length")]
    [InlineData("NullableValue")]
    [InlineData("CompoundDivision")]
    [InlineData("CallOfFunctionThatMayThrow")]
    [InlineData("StringLength")]
    [InlineData("ClampedValue")]
    [InlineData("StaticComputedProperty")]
    [InlineData("RootUserConversion")]
    [InlineData("NullableRootUserConversion")]
    [InlineData("NullableWrapOfArray")]
    public void MayTrap_ExpressionThatMayRaise_IsTrue(string name) =>
        Assert.True(MayTrap(name));

    // The implicit conversion C# applies to the operand shares its syntax with it, and op_Implicit may throw
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void EmitsCheck_OperandWithThrowingUserConversion_IsTrue()
    {
        // mutant: classifying the operand without lifting it to its implicit conversion makes this false
        var body = GetBody("ExpressionTrapCases.Traps", "RootUserConversion");
        Assert.True(ExpressionTraps.EmitsCheck(body, s_compilation.GetSemanticModel(body.SyntaxTree)));
    }

    // A lowered copy of the operand reaches its operation through the original-span annotation, and the conversion
    // above that operation has the syntax of the original node, not of the copy
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void EmitsCheck_LoweredCopyOfOperandWithThrowingUserConversion_IsTrue()
    {
        // mutant: comparing the conversion's syntax with the copy instead of the operation's syntax makes this false
        var body = GetBody("ExpressionTrapCases.Traps", "RootUserConversion");
        var copy = SyntaxFactory.IdentifierName(((IdentifierNameSyntax)body).Identifier.ValueText)
            .WithAdditionalAnnotations(new SyntaxAnnotation(
                LoweringAnnotations.OriginalSpanAnnotationKind,
                LoweringAnnotations.FormatOriginalSpanData(body)));
        var model = s_compilation.GetSemanticModel(body.SyntaxTree);

        Assert.True(ExpressionTraps.MayTrap(copy, model));
        Assert.True(ExpressionTraps.EmitsCheck(copy, model));
    }

    // The Skip after a selector that may trap stays in the loop, so the selector runs for the element it drops
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("DividingSelectThenSkip")]
    [InlineData("IndexingSelectThenSkip")]
    public void CountRangeStages_StopsAfterATrappingSelector(string name)
    {
        // mutant: CountRangeStages without the trap check folds the Skip as for the pure selector
        Assert.Equal(CountRangeStages("PureSelectThenSkip") - 1, CountRangeStages(name));
        Assert.Equal(1, CountRangeStages(name));
    }

    private static int CountRangeStages(string name)
    {
        var body = GetBody("ExpressionTrapCases.Chains", name);
        var model = s_compilation.GetSemanticModel(body.SyntaxTree);
        var terminal = (InvocationExpressionSyntax)body;
        var symbol = model.GetSymbolInfo(terminal).Symbol as IMethodSymbol ??
                     throw new InvalidOperationException($"The chain of '{name}' does not bind.");
        Assert.True(StackLinqChainExtractor.TryExtract(terminal, model, symbol, out var chain));
        return StackLinqChainExtractor.CountRangeStages(in chain, model);
    }

    private static bool MayTrap(string name)
    {
        var body = GetBody("ExpressionTrapCases.Traps", name);
        return ExpressionTraps.MayTrap(body, s_compilation.GetSemanticModel(body.SyntaxTree));
    }

    private static ExpressionSyntax GetBody(string typeName, string name)
    {
        var type = s_compilation.GetTypeByMetadataName(typeName) ??
                   throw new InvalidOperationException($"Type '{typeName}' not found.");
        var method = type.GetMembers(name).OfType<IMethodSymbol>().First();
        var declaration = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences[0].GetSyntax();
        return declaration.ExpressionBody?.Expression ??
               throw new InvalidOperationException($"Method '{name}' has no expression body.");
    }
}
