#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Semantics;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// Which element accesses of a stack array <see cref="ElementBounds"/> proves to be in range (no check is written)
/// and which it leaves checked. The run-time tests cannot tell the two apart, since both give the same result for an
/// index inside the array; a proof that is too narrow would pass them all.
/// </summary>
[Category(TestCategory.Compiler)]
public class ElementBoundsEliminationTests
{
    [Scenario(TestScenario.HappyPath)]
    [Theory]
    [InlineData("ConstantInside")]
    [InlineData("CountUpBelowLength")]
    [InlineData("CountUpToLastIndex")]
    [InlineData("CountUpByTwo")]
    [InlineData("CountUpBelowLengthProperty")]
    [InlineData("CountUpBelowLastIndex")]
    [InlineData("CountDownToZero")]
    [InlineData("CountDownByTwo")]
    [InlineData("IncrementedAsAnElementIndexOnly")]
    [InlineData("ByteIndex")]
    [InlineData("CountDownBelowMinusOne")]
    [InlineData("CountUpToLastIndexInclusive")]
    [InlineData("ZeroLengthArray")]
    [InlineData("NestedInnerVariable")]
    [InlineData("LoopInsideALambda")]
    [InlineData("ElementTargetsOnly")]
    [InlineData("ElementPassedByReference")]
    [InlineData("InlineArrayInside")]
    [InlineData("ByteIndexInto256")]
    [InlineData("PointerFromStackalloc")]
    [InlineData("MaskedIntoEight")]
    [InlineData("MaskedFromTheLeft")]
    [InlineData("MaskedByTheSmallerOfTwo")]
    // mutant: MaskLimit returning null keeps every masked index checked
    // mutant: IsLoopVariableInRange returning false keeps every loop access checked
    public void TryGetCheckedLength_IndexProvenInsideTheArray_NeedsNoCheck(string method)
    {
        Assert.False(NeedsCheck(method));
    }

    [Scenario(TestScenario.SadPath)]
    [Theory]
    [InlineData("ConstantOutside")]
    [InlineData("ConstantNegative")]
    [InlineData("CountUpPastLength")]
    [InlineData("CountUpBelowFive")]
    [InlineData("CountUpFromNegative")]
    [InlineData("CountDownFromLength")]
    [InlineData("CountDownPastZero")]
    [InlineData("WrittenInBody")]
    [InlineData("PassedByReference")]
    [InlineData("ChangedByASecondDeclarator")]
    [InlineData("ChangedByALambda")]
    [InlineData("AfterTheLoop")]
    [InlineData("IndexOutsideAnyLoop")]
    [InlineData("WrappedBound")]
    [InlineData("WrappedStart")]
    [InlineData("ThisRefReceiver")]
    [InlineData("RefReturnedFromThisRef")]
    [InlineData("ChangedThroughARefLocal")]
    [InlineData("InQueryClause")]
    [InlineData("StoredLambda")]
    [InlineData("LocalFunctionInBody")]
    [InlineData("PreIncrementInBody")]
    [InlineData("PostDecrementInBody")]
    [InlineData("OutArgument")]
    [InlineData("InArgumentWithTheKeyword")]
    [InlineData("InArgumentWithoutTheKeyword")]
    [InlineData("DeconstructionTarget")]
    [InlineData("ParenthesizedTarget")]
    [InlineData("IndexWithAnOffset")]
    [InlineData("NotEqualCondition")]
    [InlineData("ConjunctionCondition")]
    [InlineData("ParameterBound")]
    [InlineData("CountDownBelowMinusTwo")]
    [InlineData("CountUpToLengthInclusive")]
    [InlineData("BoundOfAnotherArray")]
    [InlineData("BoundMinusANegative")]
    [InlineData("BoundMinusTheMinimumInt")]
    [InlineData("NestedOuterVariable")]
    [InlineData("InnerHeaderChangesTheOuterVariable")]
    [InlineData("LongVariable")]
    [InlineData("CommaIncrementors")]
    [InlineData("CountUpWithTheWrongComparison")]
    [InlineData("CountDownWithTheWrongComparison")]
    [InlineData("InitializerInsteadOfADeclaration")]
    [InlineData("InlineArrayOutside")]
    [InlineData("WideConstant")]
    [InlineData("ByteIndexInto255")]
    [InlineData("SByteIndex")]
    [InlineData("RemainderOfAnInt")]
    [InlineData("MaskedPastTheLength")]
    [InlineData("MaskedIntoTooShortArray")]
    [InlineData("MaskedByANegativeConstant")]
    [InlineData("ComposedWithOr")]
    public void TryGetCheckedLength_IndexNotProvenInsideTheArray_KeepsTheCheck(string method)
    {
        Assert.True(NeedsCheck(method));
    }

    private static bool NeedsCheck(string method)
    {
        var (_, tree, model) = RoslynTestUtility.GetTestCaseContext("Semantics/ElementBoundsCases.cs");
        var access = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.Text == method)
            .DescendantNodes()
            .OfType<ElementAccessExpressionSyntax>()
            .First();

        var needsCheck = ElementBounds.TryGetCheckedLength(access, model, out var length);

        if (needsCheck)
        {
            Assert.Equal(ExpectedLength(method), length);
        }

        return needsCheck;
    }

    // The length of the array that each case indexes
    private static int ExpectedLength(string method) =>
        method switch
        {
            "ByteIndexInto255" => 255,
            "ByteIndexInto256" or "SByteIndex" => 256,
            "MaskedPastTheLength" or "MaskedByANegativeConstant" or "ComposedWithOr" => 8,
            _ => 4
        };

    // The bound of a loop is an int that C# computes without wrapping around: a length minus a negative constant (the
    // difference is larger than the length, and wraps for int.MinValue) is not a bound
    // mutant: TryGetBound without the test of the constant (right >= 0) accepts s.Length - (-1) as 5
    [Scenario(TestScenario.SadPath)]
    [Theory]
    [InlineData("BoundMinusANegative")]
    [InlineData("BoundMinusTheMinimumInt")]
    public void TryGetBound_LengthMinusANegativeConstant_IsNotABound(string method)
    {
        var (bound, model) = LoopBound(method);

        Assert.False(ElementBounds.TryGetBound(bound, model, out _));
    }

    [Scenario(TestScenario.HappyPath)]
    [Theory]
    [InlineData("CountUpBelowLength", 4)]
    [InlineData("CountUpBelowLastIndex", 3)]
    public void TryGetBound_ConstantOrLengthMinusAConstant_IsTheBound(string method, int expected)
    {
        var (expression, model) = LoopBound(method);

        Assert.True(ElementBounds.TryGetBound(expression, model, out var bound));
        Assert.Equal(expected, (int)bound);
    }

    private static (ExpressionSyntax Bound, SemanticModel Model) LoopBound(string method)
    {
        var (_, tree, model) = RoslynTestUtility.GetTestCaseContext("Semantics/ElementBoundsCases.cs");
        var condition = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(declaration => declaration.Identifier.Text == method)
            .DescendantNodes()
            .OfType<ForStatementSyntax>()
            .Select(static loop => loop.Condition)
            .OfType<BinaryExpressionSyntax>()
            .First();
        return (condition.Right, model);
    }
}
