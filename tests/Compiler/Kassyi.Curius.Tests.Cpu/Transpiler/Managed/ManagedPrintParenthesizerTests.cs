#nullable enable
using Kassyi.Curius.Compiler.Transpiler;

namespace Kassyi.Curius.Tests.Cpu.Transpiler.Managed;

/// <summary>
/// Unit tests for the parentheses that <see cref="ManagedStateMachineEmitter.ToSource"/> removes before it prints a
/// managed body: the lowering puts a temporary name where a call was, <c>(temp)!</c>, and the C# compiler reads
/// <c>(name)</c> followed by <c>!</c> or <c>with</c> as the start of a cast.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class ManagedPrintParenthesizerTests
{
    private static ParenthesizedExpressionSyntax Parenthesized(string name) =>
        SyntaxFactory.ParenthesizedExpression(SyntaxFactory.ParseExpression(name));

    private static ExpressionSyntax NullForgiving(ExpressionSyntax operand) =>
        SyntaxFactory.PostfixUnaryExpression(SyntaxKind.SuppressNullableWarningExpression, operand);

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("tmp", "tmp!")]
    [InlineData("__curius_warp_temp_0", "__curius_warp_temp_0!")]
    [InlineData("__curius_ctx.__curius_call_temp_1", "__curius_ctx.__curius_call_temp_1!")]
    [InlineData("a.b.c", "a.b.c!")]
    [InlineData("global::N.tmp", "global::N.tmp!")]
    [InlineData("Id<int>", "Id<int>!")]
    public void ToSource_NameInParenthesesBeforeNullForgiving_DropsTheParentheses(string name, string expected) =>
        Assert.Equal(expected, ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized(name))));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToSource_NameInParenthesesBeforeNullForgiving_ReadsBackAsThePostfixOperator()
    {
        var printed = ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized("tmp")));

        var reread = SyntaxFactory.ParseExpression(printed);

        Assert.Equal(SyntaxKind.SuppressNullableWarningExpression, reread.Kind());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToSource_NameInParenthesesBeforeWith_DropsTheParenthesesAndReadsBackAsWith()
    {
        var initializer = SyntaxFactory.InitializerExpression(
            SyntaxKind.WithInitializerExpression,
            SyntaxFactory.SingletonSeparatedList<ExpressionSyntax>(SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression,
                SyntaxFactory.IdentifierName("B"),
                SyntaxFactory.ParseExpression("3"))));
        var with = SyntaxFactory.WithExpression(Parenthesized("__curius_ctx.__curius_call_temp_1"), initializer);

        var printed = ManagedStateMachineEmitter.ToSource(with);

        // The initializer is printed on several lines, so the check reads the text back
        var reread = Assert.IsType<WithExpressionSyntax>(SyntaxFactory.ParseExpression(printed));
        Assert.Equal(SyntaxKind.SimpleMemberAccessExpression, reread.Expression.Kind());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ToSource_NullForgivingNameFollowedByMemberAccess_DropsTheParentheses()
    {
        var access = SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            NullForgiving(Parenthesized("tmp")),
            SyntaxFactory.IdentifierName("A"));

        Assert.Equal("tmp!.A", ManagedStateMachineEmitter.ToSource(access));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SyntaxKind.PostIncrementExpression, "tmp++")]
    [InlineData(SyntaxKind.PostDecrementExpression, "tmp--")]
    public void ToSource_NameInParenthesesBeforeIncrementOrDecrement_DropsTheParentheses(
        SyntaxKind kind,
        string expected) =>
        Assert.Equal(
            expected,
            ManagedStateMachineEmitter.ToSource(SyntaxFactory.PostfixUnaryExpression(kind, Parenthesized("tmp"))));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToSource_NameInParenthesesAsReceiverOfInvocationElementAndMember_DropsTheParentheses()
    {
        var invocation = SyntaxFactory.InvocationExpression(Parenthesized("callback"));
        var element = SyntaxFactory.ElementAccessExpression(
            Parenthesized("table"),
            SyntaxFactory.BracketedArgumentList(
                SyntaxFactory.SingletonSeparatedList(SyntaxFactory.Argument(SyntaxFactory.ParseExpression("0")))));
        var member = SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            Parenthesized("holder"),
            SyntaxFactory.IdentifierName("Field"));

        Assert.Equal("callback()", ManagedStateMachineEmitter.ToSource(invocation));
        Assert.Equal("table[0]", ManagedStateMachineEmitter.ToSource(element));
        Assert.Equal("holder.Field", ManagedStateMachineEmitter.ToSource(member));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ToSource_NameInParenthesesAsLeftOperandOfBinary_KeepsTheParentheses()
    {
        // Without them "a < b > (c)" is read as the call of a generic method a<b>(c)
        var binary = SyntaxFactory.ParseExpression("(a) < b > (c)");

        var printed = ManagedStateMachineEmitter.ToSource(binary);

        Assert.Equal("(a) < b > (c)", printed);
        Assert.Equal(SyntaxKind.GreaterThanExpression, SyntaxFactory.ParseExpression(printed).Kind());
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("(tmp) + 1")]
    [InlineData("M((tmp))")]
    [InlineData("(tmp) ? 1 : 2")]
    [InlineData("(tmp) == 0")]
    [InlineData("(tmp)?.A")]
    public void ToSource_NameInParenthesesInAnotherPosition_KeepsTheParentheses(string source)
    {
        var printed = ManagedStateMachineEmitter.ToSource(SyntaxFactory.ParseExpression(source));

        Assert.Equal(source, printed);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("f()")]
    [InlineData("a + b")]
    [InlineData("a[0]")]
    public void ToSource_NonNameInParenthesesBeforeNullForgiving_KeepsTheParentheses(string inner)
    {
        var printed = ManagedStateMachineEmitter.ToSource(NullForgiving(Parenthesized(inner)));

        Assert.Equal($"({inner})!", printed);
    }
}
