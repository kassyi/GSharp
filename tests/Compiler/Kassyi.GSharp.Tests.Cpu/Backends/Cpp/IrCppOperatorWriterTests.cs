#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Cpp.Support;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Building;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Naming;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ writer of the operators, the conditional, the conversions and the variables passed by reference on its own:
/// the text each form of the decision gives, with the text derived from the rules of the syntax route it replaces.
/// The environment writes the metadata name of a type, so a cast to <c>long</c> is written <c>(Int64)</c>.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppOperatorWriterTests
{
    internal const string CasesFile = "Ir/IrCppOperatorCases.cs";
    internal const string CasesType = "IrCppOperatorCases.Operators";

    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_UIntPlusInt_ConvertsBothOperandsToLong()
    {
        var scene = Scene("MixedUnsigned");

        // C# adds a uint and an int as longs; C++ would add them as unsigned int (#671)
        Assert.Equal($"(Int64){scene.Name("u")}+(Int64){scene.Name("i")}", scene.Spell(scene.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_DivideByAnyInt_PassesTheSiteLast()
    {
        var scene = Scene("Divide");

        // No comma is followed by a space; the device function has no table, so the site is a string with the place
        var site = $"\"{DivisorCheck.Message} at {SourcePlace.Unknown}\"";
        Assert.Equal($"{GSharpInternalNames.IntegerSemantics.DivideInt32}({scene.Name("a")},{scene.Name("b")},{site})",
            scene.Spell(scene.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_ShiftOfUIntByVariable_MasksTheCount()
    {
        var uints = Scene("ShiftUInt");
        var ulongs = Scene("ShiftULong");

        Assert.Equal($"{uints.Name("u")}<<({uints.Name("y")}&31)", uints.Spell(uints.First<IrBinary>()));
        Assert.Equal($"{ulongs.Name("v")}<<({ulongs.Name("y")}&63)", ulongs.Spell(ulongs.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_ShiftByConstantOutOfRange_WritesTheMaskedConstant()
    {
        var unsigned = Scene("ShiftOutOfRange");
        var signed = Scene("ShiftInt");

        // 33 & 31 is 1
        Assert.Equal($"{unsigned.Name("u")}<<1", unsigned.Spell(unsigned.First<IrBinary>()));
        // A signed shift left is a call of the Prelude, which masks the count itself
        Assert.Equal($"{GSharpInternalNames.IntegerSemantics.ShiftLeftInt32}({signed.Name("x")},33)",
            signed.Spell(signed.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_FloatRemainder_IsFmodOfTheConvertedOperands()
    {
        var single = Scene("FloatRemainder");
        var mixed = Scene("MixedRemainder");

        Assert.Equal($"fmodf({single.Name("f")},2.5f)", single.Spell(single.First<IrBinary>()));
        // C# computes float % double as double; fmod of two types is a host-only template
        Assert.Equal($"fmod((Double){mixed.Name("f")},{mixed.Name("d")})", mixed.Spell(mixed.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_NarrowEnumOr_CastsTheResultBack()
    {
        var scene = Scene("NarrowOr");

        Assert.Equal($"(Byte)({scene.Name("a")}|{scene.Name("b")})", scene.Spell(scene.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_NegatedInteger_UsesTheNegationHelper()
    {
        var scene = Scene("Negate");

        var helper = GSharpInternalNames.IntegerSemantics.NegateInt32;
        Assert.Equal($"{helper}({scene.Name("x")})", scene.Spell(scene.First<IrUnary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_NegatedUnsigned_NegatesTheLongOperand()
    {
        var scene = Scene("NegateUnsigned");

        // -u is a long in C#, an unsigned int in C++ (#671); the converted operand cannot merge with the operator
        Assert.Equal($"-(Int64){scene.Name("u")}", scene.Spell(scene.First<IrUnary>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_FoldedShift_WritesTheValue()
    {
        var scene = Scene("FoldedShift");

        // 3 << 33 is 3 << 1
        Assert.Equal("6", scene.Spell(scene.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_NegatedLiteral_IsTheFoldedValueAtItsUse()
    {
        var floating = Scene("NegatedFloat");
        var negatedInt = Scene("NegatedInt");
        var parenthesized = Scene("NegatedParenthesized");

        var folded = floating.First<IrUnary>().Decided.Folded ?? throw new InvalidOperationException("Not folded.");
        // The type of the place that uses -1.5f: it is converted to double there
        Assert.Equal(SpecialType.System_Double, folded.Type.SpecialType);
        Assert.Equal("(-1.5)", floating.Spell(floating.First<IrUnary>()));
        // A negative value is written in parentheses, so that no operator in front of it reads it as part of a sign
        Assert.Equal("(-5)", negatedInt.Spell(negatedInt.First<IrUnary>()));
        // The literal in parentheses is no negated literal: no folded value, the operator and its operand as written
        Assert.Null(parenthesized.First<IrUnary>().Decided.Folded);
        Assert.Equal("-(1.5f)", parenthesized.Spell(parenthesized.First<IrUnary>()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_FloatDivisionByConstantZero_IsNotSupported()
    {
        var constant = Scene("ConstantZeroDivision");
        var variable = Scene("VariableZeroDivision");

        var folded = constant.First<IrBinary>();
        var support = IrCppSupport.Of(folded, null, s_plain);
        Assert.False(support.IsSupported);
        Assert.Equal("FloatDivisionByZero", support.Shape);
        Assert.Throws<InvalidOperationException>(() => constant.Spell(folded));
        // Only a division where C# folds the value is written as that value; here the operator gives the IEEE value
        Assert.True(IrCppSupport.Of(variable.First<IrBinary>(), null, s_plain).IsSupported);
        Assert.Equal($"{variable.Name("x")}/0.0", variable.Spell(variable.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_Conditional_IsAlwaysParenthesized()
    {
        var plain = Scene("Conditional");
        var parenthesized = Scene("ConditionalParenthesized");

        var text = $"({plain.Name("c")}?{plain.Name("a")}:{plain.Name("b")})";
        Assert.Equal(text, plain.Spell(plain.First<IrConditional>()));
        var inner = parenthesized.First<IrConditional>();
        Assert.Equal(1, inner.Parentheses);
        Assert.Equal($"(({parenthesized.Name("c")}?{parenthesized.Name("a")}:{parenthesized.Name("b")}))",
            parenthesized.Spell(inner));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_ConditionalOfMixedTypes_ConvertsEachBranch()
    {
        var scene = Scene("ConditionalMixed");

        Assert.Equal($"({scene.Name("c")}?(Int64){scene.Name("u")}:(Int64){scene.Name("i")})",
            scene.Spell(scene.First<IrConditional>()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_OperatorSpacing_SeparatesTheSameSign()
    {
        var spaced = Scene("SpacedMinus");
        var parenthesized = Scene("ParenthesizedMinus");
        var negation = Scene("Negate");

        Assert.Equal($"{spaced.Name("a")}- -{spaced.Name("b")}", spaced.Spell(spaced.First<IrBinary>()));
        Assert.Equal($"{parenthesized.Name("a")}-(-{parenthesized.Name("b")})",
            parenthesized.Spell(parenthesized.First<IrBinary>()));
        // A negation that is a call of a function begins with its name, whatever its operator is
        Assert.True(IrCppSpacing.StartsWithSign(spaced.First<IrUnary>(), '-'));
        Assert.False(IrCppSpacing.StartsWithSign(negation.First<IrUnary>(), '-'));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_NegationOfNegation_KeepsTheSignsApart()
    {
        var scene = Scene("DoubleNegation");

        var outer = scene.First<IrUnary>(static unary => unary.Operand is IrUnary);

        Assert.Equal($"- -{scene.Name("a")}", scene.Spell(outer));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_ConvertedTemporary_IsWrittenBare()
    {
        var scene = SequencedScene(IrSequenceTestCases.Forms, IrSequenceTestCases.FormsType, "RemainderWithFloat");

        // NextF(ref f) % f: the float is read into a double temporary of its own, which holds the converted value
        var binary = scene.First<IrBinary>();
        var left = Assert.IsType<IrVariableReference>(IrCppOperand.Unconverted(binary.Left));
        var right = Assert.IsType<IrVariableReference>(IrCppOperand.Unconverted(binary.Right));
        Assert.Equal(IrVariableKind.Temporary, right.Variable.Kind);
        Assert.Equal(IrDeclaredTypeForm.Named, right.Variable.DeclaredTypeForm);
        Assert.Equal(SpecialType.System_Double, binary.Type.SpecialType);
        Assert.Equal($"fmod({scene.Names[left.Variable]},{scene.Names[right.Variable]})", scene.Spell(binary));
        // Told to convert it, the writer still writes the temporary as it is: it holds the converted value
        Assert.Equal(scene.Names[right.Variable], scene.SpellOperand(right, converts: true, binary.Type));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_FloatToInteger_UsesTheHelperAndCastsNarrowTargets()
    {
        var integer = Scene("FloatToInt");
        var narrow = Scene("FloatToByte");

        var wide = integer.First<IrConversion>(IsFloatToInteger);
        var small = narrow.First<IrConversion>(IsFloatToInteger);
        Assert.False(wide.Decided.NeedsCast);
        Assert.True(small.Decided.NeedsCast);
        var helper = GSharpInternalNames.IntegerSemantics.ConvertToInt32;
        Assert.Equal($"{helper}({integer.Name("f")})", integer.Spell(wide));
        Assert.Equal($"(Byte){helper}({narrow.Name("f")})", narrow.Spell(small));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_Conversions_FollowTheirForm()
    {
        var explicitCast = Scene("ExplicitCast");
        var implicitWiden = Scene("ImplicitWiden");
        var folded = Scene("FoldedCast");

        Assert.Equal($"(Int64){explicitCast.Name("x")}", explicitCast.Spell(explicitCast.First<IrConversion>(
            static conversion => conversion.Decided.Form == IrConversionForm.Cast)));
        // The conversion C# inserted writes no cast of its own: the node that holds it decides
        Assert.Equal(implicitWiden.Name("x"), implicitWiden.Spell(implicitWiden.First<IrConversion>(
            static conversion => conversion.Decided.Form == IrConversionForm.Transparent)));
        Assert.Equal("6", folded.Spell(folded.First<IrConversion>(
            static conversion => conversion.Decided.Form == IrConversionForm.Folded)));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_RefParameter_IsDereferenced()
    {
        var byRef = Scene("RefRead");
        var readOnly = Scene("InRead");

        var reference = byRef.First<IrVariableReference>(static read => read.Variable.Name == "r");
        Assert.Equal($"(*{byRef.Name("r")})", byRef.Spell(reference));
        var input = readOnly.First<IrVariableReference>(static read => read.Variable.Name == "r");
        Assert.Equal($"(*{readOnly.Name("r")})", readOnly.Spell(input));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_KernelInParameter_IsNotSupported()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "using Kassyi.GSharp.Core;\n" +
            "public static class KernelInput\n" +
            "{\n" +
            "    [GpuKernel]\n" +
            "    public static void Entry(in int r, int[] o) { int t = r; }\n" +
            "}\n");
        var method = IrTestCases.FindMethod(compilation, "KernelInput", "Entry");
        var built = IrBuilder.TryBuild(method, compilation, CancellationToken.None) ??
                    throw new InvalidOperationException("No IR for the kernel.");
        var reference = IrNodeChildren.DescendantsAndSelf(built.Body)
            .OfType<IrVariableReference>()
            .First(static read => read.Variable.Name == "r");

        var support = IrCppSupport.Of(reference, null, s_plain);

        Assert.False(support.IsSupported);
        Assert.Equal("KernelInParameter", support.Shape);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_UnsupportedOperator_Throws()
    {
        var scene = Scene("SpacedMinus");
        var template = scene.First<IrBinary>();
        var kind = new IrOperator<BinaryOperatorKind>(BinaryOperatorKind.UnsignedRightShift, null, false);
        var unsigned = new IrBinary(kind, template.Left, template.Right, template.Type, template.Category,
                template.ConstantValue, template.Source)
            .WithDecision(new IrBinaryDecision(null, null, null, null, 0, null, null, false, false, null));

        Assert.Throws<InvalidOperationException>(() => scene.Spell(unsigned));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_UnsignedRightShift_IsAnOperatorOnlyForAnUnsignedType()
    {
        var signed = Scene("UnsignedShiftInt");
        var signedConstant = Scene("UnsignedShiftIntConstant");
        var unsigned = Scene("UnsignedShiftUInt");
        var unsignedConstant = Scene("UnsignedShiftUIntConstant");

        // A signed >>> is the call of the Prelude; an unsigned one is the plain shift, with the count masked
        var helper = GSharpInternalNames.IntegerSemantics.UnsignedShiftRightInt32;
        Assert.Equal($"{helper}({signed.Name("x")},{signed.Name("y")})", signed.Spell(signed.First<IrBinary>()));
        Assert.Equal($"{helper}({signedConstant.Name("x")},3)", signedConstant.Spell(signedConstant.First<IrBinary>()));
        Assert.Equal($"{unsigned.Name("u")}>>({unsigned.Name("y")}&31)", unsigned.Spell(unsigned.First<IrBinary>()));
        // 40 & 31 is 8
        Assert.Equal($"{unsignedConstant.Name("u")}>>8", unsignedConstant.Spell(unsignedConstant.First<IrBinary>()));
    }

    // The decision of a >>> on a char (promoted to int) is the signed helper, so only the types themselves reach the
    // test: the unsigned types and the char have no sign, the signed ones are not a C++ shift
    [Theory]
    [InlineData(SpecialType.System_Byte, true)]
    [InlineData(SpecialType.System_UInt16, true)]
    [InlineData(SpecialType.System_UInt32, true)]
    [InlineData(SpecialType.System_UInt64, true)]
    [InlineData(SpecialType.System_UIntPtr, true)]
    [InlineData(SpecialType.System_Char, true)]
    [InlineData(SpecialType.System_SByte, false)]
    [InlineData(SpecialType.System_Int16, false)]
    [InlineData(SpecialType.System_Int32, false)]
    [InlineData(SpecialType.System_Int64, false)]
    [InlineData(SpecialType.System_IntPtr, false)]
    [Scenario(TestScenario.Boundary)]
    public void IsShiftOperator_UnsignedRightShift_IsAnOperatorOnlyForATypeWithoutASign(SpecialType type,
        bool expected)
    {
        var left = IrTestCases.Compile(IrCppOperatorWriterTests.CasesFile).GetSpecialType(type);

        Assert.Equal(expected, IrCppShift.IsShiftOperator(BinaryOperatorKind.UnsignedRightShift, left));
        // Any other shift is an operator whatever its left operand is
        Assert.True(IrCppShift.IsShiftOperator(BinaryOperatorKind.RightShift, left));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_SignedUnsignedRightShiftWithAMask_IsNotAnOperator()
    {
        var scene = Scene("UnsignedShiftInt");
        var template = scene.First<IrBinary>();
        // The decision does not hold a mask for a signed type; if one did, >> would be the arithmetic shift
        var masked = template.WithDecision(new IrBinaryDecision(null, null, null, null, 31, null, null, false, false,
            null));

        var support = IrCppSupport.Of(masked, null, s_plain);

        Assert.False(support.IsSupported);
        Assert.Equal("UnsignedShift", support.Shape);
        Assert.Throws<InvalidOperationException>(() => scene.Spell(masked));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_ShiftByALooseCount_ParenthesizesTheCountBeforeTheMask()
    {
        var scene = Scene("ShiftLoose");

        // u << (a | b): the | binds more loosely than the & of the mask
        var shift = scene.First<IrBinary>(static binary => binary.Operator.Kind == BinaryOperatorKind.LeftShift);
        Assert.Equal($"{scene.Name("u")}<<(({scene.Name("a")}|{scene.Name("b")})&31)", scene.Spell(shift));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_NegatedLongBoundary_IsTheFoldedValueInParentheses()
    {
        var scene = Scene("NegatedLongBoundary");

        var folded = scene.First<IrUnary>().Decided.Folded ?? throw new InvalidOperationException("Not folded.");
        Assert.Equal(SpecialType.System_Int64, folded.Type.SpecialType);
        Assert.Equal(-2147483648L, folded.Value);
        var text = scene.Spell(scene.First<IrUnary>());
        Assert.Equal("(-2147483648LL)", text);
    }

    // The expected text is written out, not made by the function that writes it: the two would agree on a mistake
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_Constants_AreTheLiteralTextOfTheirValue()
    {
        var tenth = Scene("NegatedTenthFloat");
        var intMinimum = Scene("IntMinimum");
        var longMinimum = Scene("LongMinimum");
        var accented = Scene("AccentedChar");
        var subtract = Scene("SubtractNegativeConstant");

        // -0.1f is converted to double where it is used, so the float's own digits show
        Assert.Equal("(-0.10000000149011612)", tenth.Spell(tenth.First<IrUnary>()));
        Assert.Equal("(-2147483647-1)", intMinimum.Spell(intMinimum.First<IrConstant>()));
        Assert.Equal("(-9223372036854775807LL-1)", longMinimum.Spell(longMinimum.First<IrConstant>()));
        // U+00E9
        Assert.Equal("(char16_t)233", accented.Spell(accented.First<IrConstant>()));
        Assert.Equal($"{subtract.Name("a")}-(-1.5f)", subtract.Spell(subtract.First<IrBinary>()));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_ConvertedTemporary_IsNeverUnderAConversion()
    {
        var scene = SequencedScene(IrSequenceTestCases.Forms, IrSequenceTestCases.FormsType, "RemainderWithFloat");

        // The writer writes a temporary of a declared type bare because it holds its value converted already; that
        // holds only while the sequence pass puts no conversion on a read of it, which its invariants check
        var named = scene.Nodes.OfType<IrVariableReference>()
            .Where(static read => read.Variable.DeclaredTypeForm == IrDeclaredTypeForm.Named &&
                                  read.Variable.Kind == IrVariableKind.Temporary)
            .ToArray();
        Assert.NotEmpty(named);
        Assert.DoesNotContain(scene.Nodes.OfType<IrConversion>(),
            static conversion => IrCppOperand.Unconverted(conversion.Operand) is IrVariableReference
            {
                Variable: { Kind: IrVariableKind.Temporary, DeclaredTypeForm: IrDeclaredTypeForm.Named }
            });
    }

    private static bool IsFloatToInteger(IrConversion conversion) =>
        conversion.Decided.Form == IrConversionForm.FloatToInteger;

    private static IrCppSpellingScene Scene(string name) => SequencedScene(CasesFile, CasesType, name);

    private static IrCppSpellingScene SequencedScene(string testCase, string type, string name) =>
        IrCppSpellingScene.Create(testCase, type, name, s_plain);
}
