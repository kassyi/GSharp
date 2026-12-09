#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Cpp.Support;
using Kassyi.GSharp.Compiler.Dialects;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Marshaling;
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

    // The writer spells four forms; a form added to the decision stays with the syntax route until it is listed
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_ConversionForm_IsSpelledOnlyWhereTheWriterSpellsIt()
    {
        var template = First<IrConversion>("ExplicitCast", Form(IrConversionForm.Cast));
        IrConversionForm[] spelledByWriter =
        [
            IrConversionForm.Transparent, IrConversionForm.Folded, IrConversionForm.FloatToInteger,
            IrConversionForm.Cast
        ];

        foreach (var form in Enum.GetValues<IrConversionForm>())
        {
            // The row reads the form alone: the helper and the constant of the decision are not part of its answer
            var conversion = template.WithDecision(new IrConversionDecision(form, null, false, null));

            if (spelledByWriter.Contains(form))
            {
                AssertSpelled(conversion, form.ToString());
            }
            else
            {
                AssertUnspelled(conversion, form.ToString());
            }
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_FloatDivision_IsUnspelledOnlyWhereCSharpFoldsTheValue()
    {
        AssertUnspelled(First<IrBinary>("ConstantZeroDivision"), "FloatDivisionByZero");
        AssertSpelled(First<IrBinary>("VariableZeroDivision"), "Plain");
    }

    // A decision holds one form in practice, but the writer tests them in an order: when several are set, the first
    // of the order wins, and the rows and the writer agree on it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_BinaryShape_FollowsTheOrderOfTheWriter()
    {
        var template = First<IrBinary>("SpacedMinus");
        IrCppBinaryShape[] order =
        [
            IrCppBinaryShape.Remainder, IrCppBinaryShape.Helper, IrCppBinaryShape.Shift, IrCppBinaryShape.NarrowEnum,
            IrCppBinaryShape.Promoted, IrCppBinaryShape.Plain
        ];

        for (var first = 0; first < order.Length; first++)
        {
            // Every form from order[first] on is set
            var rest = order[first..];
            var decision = new IrBinaryDecision(null, rest.Contains(IrCppBinaryShape.Remainder) ? "fmodf" : null,
                rest.Contains(IrCppBinaryShape.Helper) ? "Helper" : null, null,
                rest.Contains(IrCppBinaryShape.Shift) ? 31 : 0,
                rest.Contains(IrCppBinaryShape.NarrowEnum) ? template.Type : null,
                rest.Contains(IrCppBinaryShape.Promoted) ? template.Type : null, false, false, null);

            Assert.Equal(order[first], IrCppBinaryShapes.Of(template.WithDecision(decision)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.HappyPath)]
    public void Of_OperatorRows_AnswerTheSameOnEveryRoute(bool decidedForCuda)
    {
        // The decisions depend on the dialect they were made for, and the rows must not
        var dialect = decidedForCuda ? HostDialects.Cuda : HostDialects.Cpu;
        T F<T>(string method, Func<T, bool>? where = null) where T : IrNode => First<T>(method, where, dialect);

        IrNode[] nodes =
        [
            F<IrUnary>("NegatedInt"), F<IrUnary>("Negate"), F<IrUnary>("UserDefinedNegate"),
            F<IrBinary>("FoldedShift"), F<IrBinary>("Divide"), F<IrBinary>("FloatRemainder"),
            F<IrBinary>("ShiftUInt"), F<IrBinary>("NarrowOr"), F<IrBinary>("MixedUnsigned"),
            F<IrBinary>("ConstantZeroDivision"), F<IrBinary>("UserDefinedAdd"), UnsignedShift(),
            F<IrLogical>("Logical"), F<IrConditional>("Conditional"),
            F<IrConditional>("NullableConditional"), F<IrConditional>("ArrayConditional"),
            AsRefConditional(F<IrConditional>("Conditional")),
            F<IrConversion>("ExplicitCast", Form(IrConversionForm.Cast)),
            F<IrConversion>("ImplicitWiden", Form(IrConversionForm.Transparent)),
            F<IrConversion>("FloatToInt", Form(IrConversionForm.FloatToInteger)),
            F<IrConversion>("Boxing", Form(IrConversionForm.Unsupported)),
            F<IrConversion>("NullArrayCast", Form(IrConversionForm.Cast)),
            F<IrVariableReference>("RefRead", static read => read.Variable.Name == "r"),
            F<IrVariableReference>("RefLocal", static read => read.Variable.Kind == IrVariableKind.Local)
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

    private static T First<T>(string method, Func<T, bool>? where = null, ITranspilerDialect? dialect = null)
        where T : IrNode =>
        IrCppSupportTests.Nodes<T>(IrCppSupportTests.Decided(IrCppOperatorWriterTests.CasesFile,
            IrCppOperatorWriterTests.CasesType, method, dialect)).First(node => where is null || where(node));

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
