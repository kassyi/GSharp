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
    [InlineData("{ x(); }")]
    [InlineData("{ { x(); } }")]
    [InlineData("{ { { y(); z(); } w(); } }")]
    [InlineData("x();")]
    public void FirstStatementOf_NestedBlocks_IsTheInnermostFirstStatement(string branch)
    {
        var statement = SyntaxFactory.ParseStatement(branch);

        // The first statement that is not a block, in source order: the node of the input tree itself
        var expected = statement.DescendantNodesAndSelf().OfType<ExpressionStatementSyntax>().First();
        var gate = LoopExitGates.FirstStatementOf(statement);

        Assert.Same(expected, gate);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("{ }")]
    [InlineData("{ { } }")]
    public void FirstStatementOf_EmptyBlock_IsNull(string branch) =>
        Assert.Null(LoopExitGates.FirstStatementOf(SyntaxFactory.ParseStatement(branch)));
}
