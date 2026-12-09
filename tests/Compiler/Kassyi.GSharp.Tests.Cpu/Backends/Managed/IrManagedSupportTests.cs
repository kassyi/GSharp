#nullable enable
using Kassyi.GSharp.Compiler.Backends.Managed.Support;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Managed;

/// <summary>The walk of <see cref="IrManagedSupport"/> over the decided bodies of the managed route inputs.</summary>
[Category(TestCategory.Compiler)]
public class IrManagedSupportTests
{
    private static readonly string[] s_returnOfAVariable = ["IrBlock", "IrReturn", "IrVariableReference"];

    private static readonly string[] s_returnOfADivision =
        ["IrBlock", "IrReturn", "IrBinary", "IrVariableReference", "IrVariableReference"];

    public static TheoryData<string, string[]> PreOrderKinds => new()
    {
        { "ManagedDivideParameters", s_returnOfADivision },
        { "ManagedRemainderParameters", s_returnOfADivision },
        { "ManagedDivideParenthesized", s_returnOfADivision },
        { "ManagedDivideVerbatimParameter", s_returnOfADivision },
        { "ManagedDivideKeywordParameter", s_returnOfADivision },
        { "ManagedDivideExpressionBodied", s_returnOfADivision },
        { "ManagedDivideUnsigned", s_returnOfADivision },
        {
            "ManagedDivideLocal",
            [
                "IrBlock", "IrLocalDeclaration", "IrBinary", "IrVariableReference", "IrVariableReference", "IrReturn",
                "IrVariableReference"
            ]
        },
        { "ManagedReturnParameter", s_returnOfAVariable },
        { "ManagedReturnKeywordParameter", s_returnOfAVariable },
        { "ManagedReturnParenthesized", s_returnOfAVariable },
        { "ManagedReturnRefParameter", s_returnOfAVariable },
        { "ManagedReturnVerbatimParameter", s_returnOfAVariable },
        { "ManagedReturnContextualKeywordParameter", s_returnOfAVariable },
        { "ManagedExpressionBodied", s_returnOfAVariable },
        { "ManagedReturnLiteral", ["IrBlock", "IrReturn", "IrConstant"] },
        { "ManagedReturnNothing", ["IrBlock", "IrReturn"] },
        { "ManagedReturnInNestedBlock", ["IrBlock", "IrBlock", "IrReturn", "IrVariableReference"] },
        {
            "ManagedReturnLocal",
            ["IrBlock", "IrLocalDeclaration", "IrVariableReference", "IrReturn", "IrVariableReference"]
        },
        {
            "ManagedReturnKeywordLocal",
            ["IrBlock", "IrLocalDeclaration", "IrVariableReference", "IrReturn", "IrVariableReference"]
        }
    };

    [Theory]
    [MemberData(nameof(PreOrderKinds))]
    [Scenario(TestScenario.HappyPath)]
    public void Check_WithoutRows_ReportsEveryNodeInPreOrder(string method, string[] kinds)
    {
        var decided = IrManagedInputs.Decided(method);

        var keys = IrManagedSupport.Check(decided.Decided, IrManagedInputs.Profile(), []);

        Assert.Equal(kinds.Select(static kind => $"Managed:{kind}/-"), keys.Select(static key => key.ToString()));
    }
}
