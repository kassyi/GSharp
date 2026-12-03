#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Cpp.Support;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The rows of the C++ writer for the operators, the conditional, the conversions and the variables passed by
/// reference (<see cref="IrCppSupportOperators"/>): the forms the writer spells and the forms it leaves to the syntax
/// route, each with its shape.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppSupportOperatorsTests
{
    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());
    private static readonly CppBodyProfile s_stack = CppBodyProfile.For(new StackCppDialect());
    private static readonly CppBodyProfile s_cuda = CppBodyProfile.For(new GSharpCudaDialect());

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_SpelledForms_NameTheirShape()
    {
        AssertSpelled(First<IrUnary>("NegatedInt"), "Folded");
        AssertSpelled(First<IrUnary>("Negate"), "Helper");
        AssertSpelled(First<IrUnary>("NegateUnsigned"), "Promoted");
        AssertSpelled(First<IrUnary>("SpacedMinus"), "Plain");
        AssertSpelled(First<IrBinary>("FoldedShift"), "Folded");
        AssertSpelled(First<IrBinary>("Divide"), "Helper");
        AssertSpelled(First<IrBinary>("FloatRemainder"), "FloatingRemainder");
        AssertSpelled(First<IrBinary>("ShiftUInt"), "Shift");
        AssertSpelled(First<IrBinary>("NarrowOr"), "NarrowEnum");
        AssertSpelled(First<IrBinary>("MixedUnsigned"), "Promoted");
        AssertSpelled(First<IrBinary>("SpacedMinus"), "Plain");
        AssertSpelled(First<IrBinary>("VariableZeroDivision"), "Plain");
        AssertSpelled(First<IrLogical>("Logical"), "Logical");
        AssertSpelled(First<IrConditional>("Conditional"), "Plain");
        AssertSpelled(First<IrConditional>("ConditionalMixed"), "Promoted");
        AssertSpelled(First<IrConversion>("ExplicitCast", Form(IrConversionForm.Cast)), "Cast");
        AssertSpelled(First<IrConversion>("ImplicitWiden", Form(IrConversionForm.Transparent)), "Transparent");
        AssertSpelled(First<IrConversion>("FloatToInt", Form(IrConversionForm.FloatToInteger)), "FloatToInteger");
        AssertSpelled(First<IrConversion>("FoldedCast", Form(IrConversionForm.Folded)), "Folded");
        AssertSpelled(First<IrVariableReference>("RefRead", static read => read.Variable.Name == "r"),
            "RefParameter");
        AssertSpelled(First<IrVariableReference>("InRead", static read => read.Variable.Name == "r"),
            "RefParameter");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_UnspelledForms_NameTheirReason()
    {
        AssertUnspelled(First<IrBinary>("UserDefinedAdd"), "UserDefined");
        AssertUnspelled(First<IrUnary>("UserDefinedNegate"), "UserDefined");
        AssertUnspelled(First<IrBinary>("ConstantZeroDivision"), "FloatDivisionByZero");
        AssertUnspelled(UnsignedShift(), "UnsignedShift");
        AssertUnspelled(AsRefConditional(First<IrConditional>("Conditional")), "RefConditional");
        AssertUnspelled(First<IrConditional>("NullableConditional"), "NullableConditional");
        AssertUnspelled(First<IrConditional>("ArrayConditional"), "ArrayConditional");
        AssertUnspelled(First<IrConversion>("Boxing", Form(IrConversionForm.Unsupported)), "Unsupported");
        AssertUnspelled(First<IrConversion>("NullArrayCast", Form(IrConversionForm.Cast)), "NullArrayCast");
        AssertUnspelled(First<IrVariableReference>("RefLocal", static read => read.Variable.Kind ==
                                                                              IrVariableKind.Local), "RefLocal");
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_FloatDivision_IsUnspelledOnlyWhereCSharpFoldsTheValue()
    {
        AssertUnspelled(First<IrBinary>("ConstantZeroDivision"), "FloatDivisionByZero");
        AssertSpelled(First<IrBinary>("VariableZeroDivision"), "Plain");
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_OperatorRows_AnswerTheSameOnEveryRoute()
    {
        IrNode[] nodes =
        [
            First<IrUnary>("NegatedInt"), First<IrUnary>("Negate"), First<IrUnary>("UserDefinedNegate"),
            First<IrBinary>("FoldedShift"), First<IrBinary>("Divide"), First<IrBinary>("FloatRemainder"),
            First<IrBinary>("ShiftUInt"), First<IrBinary>("NarrowOr"), First<IrBinary>("MixedUnsigned"),
            First<IrBinary>("ConstantZeroDivision"), First<IrBinary>("UserDefinedAdd"), UnsignedShift(),
            First<IrLogical>("Logical"), First<IrConditional>("Conditional"),
            First<IrConditional>("NullableConditional"), First<IrConditional>("ArrayConditional"),
            AsRefConditional(First<IrConditional>("Conditional")),
            First<IrConversion>("ExplicitCast", Form(IrConversionForm.Cast)),
            First<IrConversion>("ImplicitWiden", Form(IrConversionForm.Transparent)),
            First<IrConversion>("FloatToInt", Form(IrConversionForm.FloatToInteger)),
            First<IrConversion>("Boxing", Form(IrConversionForm.Unsupported)),
            First<IrConversion>("NullArrayCast", Form(IrConversionForm.Cast)),
            First<IrVariableReference>("RefRead", static read => read.Variable.Name == "r"),
            First<IrVariableReference>("RefLocal", static read => read.Variable.Kind == IrVariableKind.Local)
        ];

        foreach (var node in nodes)
        {
            var expected = IrCppSupport.Of(node, null, s_plain);
            Assert.Equal(expected, IrCppSupport.Of(node, null, s_stack));
            Assert.Equal(expected, IrCppSupport.Of(node, null, s_cuda));
        }
    }

    // The builder keeps an && and || with a user-defined operator (operator &, operator true / false) as an opaque
    // node, so no logical node carries a method and the row needs no guard for one
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_UserDefinedLogicalOperator_IsOpaqueAndNeverALogicalNode()
    {
        var method = IrCppSupportTests.Decided(IrCppOperatorWriterTests.CasesFile, IrCppOperatorWriterTests.CasesType,
            "UserDefinedLogical");

        var nodes = IrCppSupportTests.Nodes<IrNode>(method);

        Assert.DoesNotContain(nodes, static node => node is IrLogical);
        var opaque = Assert.Single(nodes.OfType<IrOpaqueExpression>());
        AssertUnspelled(opaque, "Opaque");
    }

    private static Func<IrConversion, bool> Form(IrConversionForm form) =>
        conversion => conversion.Decided.Form == form;

    private static T First<T>(string method, Func<T, bool>? where = null) where T : IrNode =>
        IrCppSupportTests.Nodes<T>(IrCppSupportTests.Decided(IrCppOperatorWriterTests.CasesFile,
            IrCppOperatorWriterTests.CasesType, method)).First(node => where is null || where(node));

    // A binary operator that has no C++ operator and no decision that writes it another way
    private static IrBinary UnsignedShift()
    {
        var template = First<IrBinary>("SpacedMinus");
        var kind = new IrOperator<BinaryOperatorKind>(BinaryOperatorKind.UnsignedRightShift, null, false);
        return new IrBinary(kind, template.Left, template.Right, template.Type, template.Category,
                template.ConstantValue, template.Source)
            .WithDecision(new IrBinaryDecision(null, null, null, null, 0, null, null, false, false, null));
    }

    // The same conditional written as a reference conditional
    private static IrConditional AsRefConditional(IrConditional template) =>
        new IrConditional(template.Condition, template.WhenTrue, template.WhenFalse, true, template.Category,
                template.ConstantValue, template.Source)
            .WithDecision(template.Decided);

    private static void AssertSpelled(IrNode node, string shape)
    {
        var support = IrCppSupport.Of(node, null, s_plain);
        Assert.True(support.IsSupported, $"{node.GetType().Name}: {support.Shape}");
        Assert.Equal(shape, support.Shape);
    }

    private static void AssertUnspelled(IrNode node, string shape)
    {
        var support = IrCppSupport.Of(node, null, s_plain);
        Assert.False(support.IsSupported, $"{node.GetType().Name}: {support.Shape}");
        Assert.Equal(shape, support.Shape);
    }
}
