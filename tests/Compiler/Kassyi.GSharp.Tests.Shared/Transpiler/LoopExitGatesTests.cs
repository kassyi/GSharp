#nullable enable

using Kassyi.GSharp.Compiler.Lowering;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>The gate of a branch of a loop: the first statement the lanes reach, through nested blocks.</summary>
[Category(TestCategory.Compiler)]
public class LoopExitGatesTests
{
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("{ x(); }", "x();")]
    [InlineData("{ { x(); } }", "x();")]
    [InlineData("{ { { y(); z(); } w(); } }", "y();")]
    [InlineData("x();", "x();")]
    public void FirstStatementOf_NestedBlocks_IsTheInnermostFirstStatement(string branch, string expected)
    {
        var statement = SyntaxFactory.ParseStatement(branch);

        var gate = LoopExitGates.FirstStatementOf(statement);

        Assert.NotNull(gate);
        Assert.Equal(expected, gate.ToString());
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("{ }")]
    [InlineData("{ { } }")]
    public void FirstStatementOf_EmptyBlock_IsNull(string branch) =>
        Assert.Null(LoopExitGates.FirstStatementOf(SyntaxFactory.ParseStatement(branch)));
}
