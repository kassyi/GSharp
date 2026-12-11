#nullable enable
using Kassyi.GSharp.Compiler.Analysis.Checks;
using Kassyi.GSharp.Compiler.Transpiler.Helpers.Numeric;
using Kassyi.GSharp.Compiler.Transpiler.Rules.InvocationRules;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// Verifies which integer divisions <see cref="IntegerSemantics"/> writes as a Prelude function with a divisor check
/// (#718 (Array and span bounds, integer division by zero, Nullable.Value, Math.Clamp and Math.Abs(MinValue) are not
/// checked as in C#)) and which keep the C++ operator because the divisor cannot be 0, or -1 for a dividend that may be
/// the minimum of its type: the facts that <c>OperationRanges</c> makes from the bound operands, for the rule that
/// <c>DivisionCheckRuleTests</c> covers as a table.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class IntegerDivisionPlanTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Transpiler/IntegerDivisionCases.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("VariableDivisor", "__gsharp_div_i32")]
    [InlineData("VariableRemainder", "__gsharp_rem_i32")]
    [InlineData("UnsignedDivisor", "__gsharp_div_u32")]
    [InlineData("LongDivisor", "__gsharp_div_i64")]
    [InlineData("UnsignedLongRemainder", "__gsharp_rem_u64")]
    [InlineData("ByteDivisor", "__gsharp_div_i32")]
    [InlineData("MinusOneDivisor", "__gsharp_div_i32")]
    [InlineData("LongMinusOneRemainder", "__gsharp_rem_i64")]
    [InlineData("CompoundDivision", "__gsharp_div_i32")]
    [InlineData("NarrowCompoundRemainder", "__gsharp_rem_i32")]
    public void Helper_DivisorThatMayBeZeroOrMinusOne_IsTheCheckedPreludeFunction(string name, string expected)
    {
        var helper = GetHelper(name);

        Assert.Equal(expected, helper);
        Assert.True(IntegerSemantics.TakesErrorSite(expected));
    }

    // mutant: OperationRanges.Of without the range of a converted operand writes the narrow and unsigned dividends by
    // -1 as a Prelude call
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ConstantDivisor")]
    [InlineData("ConstantLongRemainder")]
    [InlineData("UnsignedConstantDivisor")]
    [InlineData("NarrowDividendByMinusOne")]
    [InlineData("UnsignedDividendByMinusOne")]
    [InlineData("CompoundConstantDivision")]
    public void Helper_DivisorProvenNeitherZeroNorMinusOneOfMinimum_KeepsTheOperator(string name) =>
        Assert.Null(GetHelper(name));

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("__gsharp_add_i32")]
    [InlineData("__gsharp_shl_i64")]
    [InlineData("fmodf")]
    public void TakesErrorSite_HelperOtherThanADivision_IsFalse(string helper) =>
        Assert.False(IntegerSemantics.TakesErrorSite(helper));

    // mutant: ManagedDivision.Plan without MayDivideMinimumByMinusOne rewrites the divisions that cannot reach it
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("VariableDivisor", "__gsharp_div_i32", "Call")]
    [InlineData("VariableRemainder", "__gsharp_rem_i32", "Call")]
    [InlineData("LongDivisor", "__gsharp_div_i64", "Call")]
    [InlineData("MinusOneDivisor", "__gsharp_div_i32", "Call")]
    [InlineData("LongMinusOneRemainder", "__gsharp_rem_i64", "Call")]
    [InlineData("CompoundDivision", "__gsharp_div_assign_i32", "AssignByReference")]
    [InlineData("PropertyCompound", "__gsharp_div_i32", "Reassign")]
    [InlineData("IndexerWithRepeatableArgument", "__gsharp_div_i32", "Reassign")]
    [InlineData("CompoundWithWritingValue", "__gsharp_div_assign_i32", "AssignByReference")]
    [InlineData("CompoundWritingItsLocal", "__gsharp_div_i32", "Reassign")]
    [InlineData("CompoundWritingItsElement", "__gsharp_div_store_i32", "ReadFirst")]
    [InlineData("ElementPropertyCompound", "__gsharp_div_property_store", "PropertyByReference")]
    [InlineData("PropertyWritingItsReceiver", "__gsharp_div_property_store", "PropertyByReference")]
    [InlineData("ObjectPropertyCompound", "__gsharp_div_property_store_of", "PropertyOfObject")]
    [InlineData("RefCallReceiverProperty", "__gsharp_div_property_store", "PropertyByReference")]
    public void ManagedPlan_DivisionThatMayDivideMinimumByMinusOne_CallsTheContext(string name, string helper,
        string form)
    {
        var plan = Assert.IsType<ManagedDivisionPlan>(GetManagedPlan(name));

        Assert.Equal(helper, plan.Helper);
        Assert.Equal(Enum.Parse<ManagedDivisionForm>(form), plan.Form);
        Assert.Equal(
            plan.Form switch
            {
                ManagedDivisionForm.ReadFirst => "__gsharp_read_ref_i32",
                ManagedDivisionForm.PropertyByReference => "__gsharp_read_property",
                ManagedDivisionForm.PropertyOfObject => "__gsharp_read_property_of",
                _ => null
            },
            plan.Reader
        );
    }

    // .NET already gives the GPU result there: a divisor that cannot be -1 (0 included, which throws as in C#; a
    // length or a block dimension), a dividend that cannot be the minimum, an unsigned or narrow operator
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("ByteDivisor")]
    [InlineData("UnsignedDivisor")]
    [InlineData("UnsignedLongRemainder")]
    [InlineData("ConstantDivisor")]
    [InlineData("NarrowDividendByMinusOne")]
    [InlineData("UnsignedDividendByMinusOne")]
    [InlineData("NarrowCompoundRemainder")]
    [InlineData("LengthDivisor")]
    [InlineData("LaunchDimensionDivisor")]
    public void ManagedPlan_DivisionThatCannotDivideMinimumByMinusOne_KeepsTheOperator(string name) =>
        Assert.Null(GetManagedPlan(name));

    // A known gap, not a safe case: the divisor is -1, so .NET throws OverflowException. An indexer whose argument
    // writes (k++) would be evaluated twice by the get and the set, and has no receiver to bind once
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedPlan_IndexerWithWritingArgument_KeepsTheOperator() =>
        Assert.Null(GetManagedPlan("IndexerWithWritingArgument"));

    // A property of a value type that a call returns by value has no variable to bind and keeps the operator (a
    // conditional access, b?.Q /= d, is not an assignment target in C#: CS0131)
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ManagedPlan_PropertyOfAReturnedValueType_KeepsTheOperator() =>
        Assert.Null(GetManagedPlan("ValueCallReceiverProperty"));

    // mutant: MathDivRemTranspilerRule.Decide answering DivisionCheck.None (a zero divisor would end the native process)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("DivRemVariable")]
    [InlineData("DivRemLongVariable")]
    [InlineData("DivRemMinusOne")]
    [InlineData("DivRemNamedDivisorFirst")]
    [InlineData("DivRemNamedMinusOneFirst")]
    [InlineData("DivRemNamedConstantDividendDivisorFirst")]
    public void DivRem_DivisorThatMayBeZeroOrMinusOne_TakesAnErrorSite(string name) =>
        Assert.Equal(DivisionCheck.Divisor, MathDivRemTranspilerRule.Decide(GetOperation(name)));

    // mutant: MathDivRemTranspilerRule.Decide answering DivisionCheck.Divisor for every call (the plain form is lost)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("DivRemConstantDivisor")]
    [InlineData("DivRemLongConstantDivisor")]
    [InlineData("DivRemNamedConstantDivisorFirst")]
    public void DivRem_DivisorProvenNeitherZeroNorMinusOne_UsesThePlainFunction(string name) =>
        Assert.Equal(DivisionCheck.None, MathDivRemTranspilerRule.Decide(GetOperation(name)));

    // mutant: ManagedDivision.MayNeedHelper answering false for a call (.NET throws OverflowException for MinValue / -1)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("DivRemVariable", "__gsharp_divrem_out_i32")]
    [InlineData("DivRemLongVariable", "__gsharp_divrem_out_i64")]
    [InlineData("DivRemMinusOne", "__gsharp_divrem_out_i32")]
    [InlineData("DivRemNamedMinusOneFirst", "__gsharp_divrem_out_i32")]
    public void ManagedPlan_DivRemThatMayDivideMinimumByMinusOne_CallsTheContext(string name, string helper) =>
        Assert.Equal(new ManagedDivisionPlan(helper, ManagedDivisionForm.Call), GetManagedPlan(name));

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("DivRemConstantDivisor")]
    [InlineData("DivRemLongConstantDivisor")]
    [InlineData("DivRemNamedConstantDivisorFirst")]
    public void ManagedPlan_DivRemThatCannotDivideMinimumByMinusOne_KeepsTheCall(string name) =>
        Assert.Null(GetManagedPlan(name));

    private static IOperation? GetOperation(string name)
    {
        var body = GetBody(name);
        return s_compilation.GetSemanticModel(body.SyntaxTree).GetOperation(body);
    }

    private static ManagedDivisionPlan? GetManagedPlan(string name)
    {
        var body = GetBody(name);
        return ManagedDivision.Plan(body, s_compilation.GetSemanticModel(body.SyntaxTree));
    }

    private static ExpressionSyntax GetBody(string name)
    {
        var type = s_compilation.GetTypeByMetadataName("IntegerDivisionCases.Divisions") ??
                   throw new InvalidOperationException("Type 'IntegerDivisionCases.Divisions' not found.");
        var method = type.GetMembers(name).OfType<IMethodSymbol>().First();
        var declaration = (MethodDeclarationSyntax)method.DeclaringSyntaxReferences[0].GetSyntax();
        return declaration.ExpressionBody?.Expression ??
               throw new InvalidOperationException($"Method '{name}' has no expression body.");
    }

    private static string? GetHelper(string name)
    {
        var body = GetBody(name);
        return s_compilation.GetSemanticModel(body.SyntaxTree).GetOperation(body) switch
        {
            IBinaryOperation binary => IntegerSemantics.GetBinaryHelper(binary),
            ICompoundAssignmentOperation compound => IntegerSemantics.GetCompoundHelper(compound),
            var other => throw new InvalidOperationException($"Method '{name}' is a {other?.Kind}.")
        };
    }
}
