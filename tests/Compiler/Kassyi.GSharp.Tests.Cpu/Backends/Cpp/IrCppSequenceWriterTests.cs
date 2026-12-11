#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Cpp.Support;
using Kassyi.GSharp.Compiler.ErrorSites;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Sequencing;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Naming;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using Microsoft.CodeAnalysis.Operations;
using static Kassyi.GSharp.Tests.Cpu.Backends.Cpp.IrBodyLoweringTests;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ writer of an <see cref="IrSequence"/>: the lambda, the order and the spelling of the temporaries, the
/// flattened operators, and the order in which the error sites are planned. No method the writer spells makes the
/// sequence pass sequence anything yet (its operands write nothing), so the tests sequence the operators and the
/// assignment of plain methods by hand with the forms of the pass (<see cref="IrBinarySequencing.Apply"/>,
/// <see cref="IrAssignmentSequencing.Apply"/>), and compare the text with the form the syntax route writes for the
/// same sequence (<c>([&amp;]() {</c>, one declaration per line, <c>return</c>, <c>}())</c>).
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppSequenceWriterTests
{
    private const string CasesFile = "Ir/IrCppSequenceCases.cs";
    private const string CasesType = "IrCppSequenceCases.Sequences";
    private const string Temporary = GSharpInternalNames.Lowering.SequenceTempPrefix;

    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_SequencedBinary_DeclaresBothOperandsThenCombinesThem()
    {
        var scene = Forced("Sum");

        Assert.Equal(
            $"([&]() {{\nauto {Temporary}0 = {scene.Name("a")};\nauto {Temporary}1 = {scene.Name("b")};\n" +
            $"return {Temporary}0+{Temporary}1;\n}}())",
            scene.Spell(scene.First<IrSequence>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_ParenthesizedSequence_KeepsTheParenthesesOfTheSource()
    {
        var scene = Forced("ParenthesizedSum");

        Assert.Equal(
            $"(([&]() {{\nauto {Temporary}0 = {scene.Name("a")};\nauto {Temporary}1 = {scene.Name("b")};\n" +
            $"return {Temporary}0+{Temporary}1;\n}}()))",
            scene.Spell(scene.First<IrSequence>()));
    }

    // The operator on the left holds a sequence: its temporaries sit beside the outer ones, the temporary of its value
    // takes the combination, and the lambda is not nested
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_SequencedOperandOnTheLeft_IsFlattenedIntoOneLambda()
    {
        var scene = Forced("Chain");

        var sequence = scene.First<IrSequence>();
        Assert.Equal(4, sequence.SideEffects.Length);
        Assert.Equal(
            $"([&]() {{\nauto {Temporary}0 = {scene.Name("a")};\nauto {Temporary}1 = {scene.Name("b")};\n" +
            $"auto {Temporary}2 = {Temporary}0+{Temporary}1;\nauto {Temporary}3 = {scene.Name("c")};\n" +
            $"return {Temporary}2+{Temporary}3;\n}}())",
            scene.Spell(sequence));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_SequencedOperandsOnBothSides_AreFlattenedLeftFirst()
    {
        var scene = Forced("BothSides");

        var sequence = scene.First<IrSequence>();
        Assert.Equal(
            $"([&]() {{\nauto {Temporary}0 = {scene.Name("a")};\nauto {Temporary}1 = {scene.Name("b")};\n" +
            $"auto {Temporary}2 = {Temporary}0+{Temporary}1;\nauto {Temporary}3 = {scene.Name("c")};\n" +
            $"auto {Temporary}4 = {scene.Name("d")};\nauto {Temporary}5 = {Temporary}3+{Temporary}4;\n" +
            $"return {Temporary}2*{Temporary}5;\n}}())",
            scene.Spell(sequence));
        Assert.Single(scene.Nodes.OfType<IrSequence>());
    }

    // The value is read below the implicit conversions, which stay at the use: the temporaries are deduced
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_PromotedOperands_ConvertTheTemporariesWhereTheyAreUsed()
    {
        var scene = Forced("Promoted");

        Assert.Equal(
            $"([&]() {{\nauto {Temporary}0 = {scene.Name("u")};\nauto {Temporary}1 = {scene.Name("i")};\n" +
            $"return (Int64){Temporary}0+(Int64){Temporary}1;\n}}())",
            scene.Spell(scene.First<IrSequence>()));
    }

    // fmod needs both operands of the type of the operation: the temporaries are declared as that type, converted
    // when they are evaluated, and are written bare
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_FloatingRemainder_DeclaresTheTemporariesAsTheTypeOfTheOperation()
    {
        var scene = Forced("MixedRemainder");

        Assert.Equal(
            $"([&]() {{\nDouble {Temporary}0 = {scene.Name("f")};\nDouble {Temporary}1 = {scene.Name("d")};\n" +
            $"return fmod({Temporary}0,{Temporary}1);\n}}())",
            scene.Spell(scene.First<IrSequence>()));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_SequencedDivision_PassesTheSiteToTheHelperOverTheTemporaries()
    {
        var scene = Forced("Divide");

        var site = $"\"{DivisorCheck.Message} at {SourcePlace.Unknown}\"";
        Assert.Equal(
            $"([&]() {{\nauto {Temporary}0 = {scene.Name("a")};\nauto {Temporary}1 = {scene.Name("b")};\n" +
            $"return {GSharpInternalNames.IntegerSemantics.DivideInt32}({Temporary}0,{Temporary}1,{site});\n}}())",
            scene.Spell(scene.First<IrSequence>()));
    }

    // The syntax route writes the cast of a parenthesized binary expression as the cast, then the parentheses of the
    // source around the lambda of the sequence
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_SequenceUnderACast_KeepsTheParenthesesOfTheSource()
    {
        var scene = Forced("Narrowed");

        var cast = scene.Nodes.OfType<IrConversion>()
            .First(static conversion => !conversion.IsImplicit && conversion.Operand is IrSequence);
        // The declaration that holds the cast takes number 0 before the sequence inside it is numbered
        Assert.Equal(
            $"(Single)(([&]() {{\nauto {Temporary}1 = {scene.Name("a")};\nauto {Temporary}2 = {scene.Name("b")};\n" +
            $"return {Temporary}1+{Temporary}2;\n}}()))",
            scene.Spell(cast));
    }

    // The target of an assignment is bound by reference first, then the value, converted to the type of the target:
    // auto&& for the first, the type of the target for the second. The assignment itself is not written yet, so the
    // sequence is written with the read of its value in place of it
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Write_SequencedAssignment_BindsTheTargetByReferenceBeforeTheValue()
    {
        var scene = Forced("AssignConverted");

        var sequence = scene.First<IrSequence>();
        var assignment = Assert.IsType<IrAssignment>(sequence.Value);
        var written = sequence.Update(sequence.SideEffects, assignment.Value);
        Assert.Equal(
            $"([&]() {{\nauto&& {Temporary}0 = {scene.Name("target")};\nInt64 {Temporary}1 = {scene.Name("value")};\n" +
            $"return {Temporary}1;\n}}())",
            scene.Spell(written));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Write_SequencedAssignment_StopsAtTheAssignmentTheWriterHasNoRowFor()
    {
        var scene = Forced("AssignConverted");

        Assert.Throws<InvalidOperationException>(() => scene.Spell(scene.First<IrSequence>()));
    }

    // What the support check says of a sequenced assignment: the sequence is not spelled, and neither is the assignment;
    // the temporaries (the reference among them) are
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Check_SequencedAssignment_ListsTheSequenceAndTheAssignment()
    {
        var scene = Forced("AssignConverted");

        var unsupported = IrCppSupport.Check(scene.Method, s_plain);

        Assert.Equal(["IrSequence", "IrAssignment"], unsupported.Select(static key => key.Kind));
        Assert.Equal("Store", unsupported[0].Shape);
    }

    [Theory]
    [InlineData("Sum")]
    [InlineData("Chain")]
    [InlineData("BothSides")]
    [InlineData("Promoted")]
    [InlineData("MixedRemainder")]
    [InlineData("Divide")]
    [InlineData("Narrowed")]
    [Scenario(TestScenario.HappyPath)]
    public void Check_SequencedOperators_AreSpelled(string name)
    {
        var scene = Forced(name);

        Assert.NotEmpty(scene.Nodes.OfType<IrSequence>());
        Assert.Empty(IrCppSupport.Check(scene.Method, s_plain));
        Assert.Equal(IrSupport.Spelled("Plain"), IrCppSupport.Of(scene.First<IrSequence>(), null, s_plain));
    }

    // The lambda of a sequence around a location returns decltype(auto) in the syntax route; the writer has no plan
    // of that, so the form is not spelled
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_SequenceAroundALocation_IsNotSpelled()
    {
        var scene = Forced("Sum");
        var sequence = scene.First<IrSequence>();
        var location = new IrSequence(sequence.Locals, sequence.SideEffects, sequence.Value, IrCategory.Location,
            sequence.Source);

        var support = IrCppSupport.Of(location, null, s_plain);

        Assert.False(support.IsSupported);
        Assert.Equal("Location", support.Shape);
    }

    // An outer operator plans its site when it is entered, before the temporaries of its operands are written
    // (IrCppSequenceSites): with a table, the entries come in the order the syntax route plans them
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void Write_SequencedDivisions_PlanTheSitesInTheOrderOfTheSyntaxRoute(bool onCuda)
    {
        ITranspilerDialect dialect = onCuda ? new GSharpCudaDialect() : new StandardCppDialect();
        var compilation = RoslynTestUtility.CreateCompilationAt("/__dummy__/IrCppDeviceFunctions.cs",
            RoslynTestUtility.ReadTestCase(DeviceFunctionCases));
        var method = IrTestCases.FindMethod(compilation, DeviceFunctionType, "Division");

        // The syntax route sequences nothing here, so its order is the order of the operators entered: x / y, p % x,
        // then the outer division, the one on its left and the one on its right
        var legacy = IrCppRouteComparer.Compare(compilation, method, dialect).Legacy;
        var scene = Forced(compilation, method, CppBodyProfile.For(dialect));
        var table = new ErrorSiteTable();
        scene.Write(table);

        Assert.Equal(5, legacy.ErrorSites.Length);
        Assert.True(legacy.ErrorSites.SequenceEqual(table.Entries));
        Assert.NotEmpty(scene.Nodes.OfType<IrSequence>());
    }

    // The value of a sequence reads its temporaries and the declarations hold the same initializers, so a sequence
    // under a cast is reached twice from the one around it; the sites stay in the order of the syntax route. Planning
    // each sequence once keeps this test at a few milliseconds; walking each level twice took about 40 seconds
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_DivisionsNestedTwentyDeep_PlanEachSiteOnceInTheOrderOfTheSyntaxRoute()
    {
        // A file of its own gives each division a place, and so a site, of its own
        var compilation = RoslynTestUtility.CreateCompilationAt("/__dummy__/IrCppSequenceCases.cs",
            RoslynTestUtility.ReadTestCase(CasesFile));
        var method = IrTestCases.FindMethod(compilation, CasesType, "NestedDivisions");

        var legacy = IrCppRouteComparer.Compare(compilation, method, s_plain.Dialect).Legacy;
        var scene = Forced(compilation, method, s_plain, BinaryOperatorKind.Divide);
        var table = new ErrorSiteTable();
        scene.Write(table);

        Assert.Equal(21, scene.Nodes.OfType<IrSequence>().Count());
        Assert.Equal(21, legacy.ErrorSites.Length);
        Assert.True(legacy.ErrorSites.SequenceEqual(table.Entries));
    }

    // A one-line change of the writer turns the tests red: the declarations in the other order
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_ReversedDeclarations_AreNotTheTextOfTheSyntaxRoute()
    {
        var scene = Forced("Sum");
        var sequence = scene.First<IrSequence>();
        var reversed = sequence.Update([.. sequence.SideEffects.Reverse()], sequence.Value);

        Assert.NotEqual(scene.Spell(sequence), scene.Spell(reversed));
    }

    // The syntax route spells an operator that ends in a sign, then a space, before an operand that begins with the same
    // sign: x - -y * (y = 2.0) sequences the product, and the space stands before the lambda (checked on the route
    // below). The sequence no longer holds the parentheses of the source of its first operand, so the writer does
    // not guess: the operator is not spelled
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_OperatorBeforeASequenceThatBeginsWithItsSign_IsNotSpelled()
    {
        var compilation = IrTestCases.Compile(CasesFile);
        var method = IrTestCases.FindMethod(compilation, CasesType, "SignedOperand");
        var legacy = IrCppRouteComparer.Compare(compilation, method, new StandardCppDialect()).Legacy;
        Assert.Contains("- ([&]() {", legacy.Source);
        var scene = Forced(compilation, method, s_plain, BinaryOperatorKind.Multiply);

        var subtraction = scene.First<IrBinary>();
        var support = IrCppSupport.Of(subtraction, null, s_plain);

        Assert.IsType<IrSequence>(subtraction.Right);
        Assert.False(support.IsSupported);
        Assert.Equal("SignedSequence", support.Shape);
    }

    // The first operand of the sequence begins with no sign: the syntax route writes no space either
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Write_OperatorBeforeASequenceThatBeginsWithAName_NeedsNoSpace()
    {
        var scene = Forced("Product", BinaryOperatorKind.Multiply);

        var subtraction = scene.First<IrBinary>();
        var written = scene.Spell(subtraction);

        Assert.True(IrCppSupport.Of(subtraction, null, s_plain).IsSupported);
        Assert.StartsWith($"{scene.Name("x")}-([&]() {{\n", written);
    }

    // The value of a call: the syntax route adds -> decltype(auto) for a callee that returns a reference and binds a
    // call tighter than a cast; the writer plans neither
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_SequenceWhoseValueIsACall_IsNotSpelled()
    {
        var scene = Forced("CallValue");

        var support = IrCppSupport.Of(WithValue(scene.First<IrCall>()), null, s_plain);

        Assert.False(support.IsSupported);
        Assert.Equal("Call", support.Shape);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_SequenceWhoseValueConvertsACall_IsNotSpelled()
    {
        var scene = Forced("CallConverted");
        var conversion = scene.Nodes.OfType<IrConversion>().First(static c => c.Operand is IrCall);

        var support = IrCppSupport.Of(WithValue(conversion), null, s_plain);

        Assert.False(support.IsSupported);
        Assert.Equal("Call", support.Shape);
    }

    // The sites of the element store of an assignment are planned before its sequence begins; IrCppSequenceSites does
    // not plan them that way
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_SequenceOfAnAssignment_IsNotSpelled()
    {
        var scene = Forced("AssignConverted");

        var sequence = scene.First<IrSequence>();
        var support = IrCppSupport.Of(sequence, null, s_plain);

        Assert.IsType<IrAssignment>(sequence.Value);
        Assert.Equal(IrSupport.Unspelled("Store"), support);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_SequenceWhoseValueIsACompoundAssignment_IsNotSpelled()
    {
        var scene = Forced("Accumulate");

        var support = IrCppSupport.Of(WithValue(scene.First<IrCompoundAssignment>()), null, s_plain);

        Assert.Equal(IrSupport.Unspelled("Store"), support);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_SequenceWhoseValueIsAnIncrement_IsNotSpelled()
    {
        var scene = Forced("Count");

        var support = IrCppSupport.Of(WithValue(scene.First<IrIncrement>()), null, s_plain);

        Assert.Equal(IrSupport.Unspelled("Store"), support);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Of_SequenceWhoseValueIsNoOperator_IsNotSpelled()
    {
        var scene = Forced("Sum");

        var support = IrCppSupport.Of(WithValue(scene.First<IrVariableReference>()), null, s_plain);

        Assert.Equal(IrSupport.Unspelled("Value"), support);
    }

    // The sequence of a sum with <value> in the place of its operator: the support row looks at the value only
    private static IrSequence WithValue(IrExpression value)
    {
        var sequence = Forced("Sum").First<IrSequence>();
        return sequence.Update(sequence.SideEffects, value);
    }

    private static Scene Forced(string name, BinaryOperatorKind? only = null)
    {
        var compilation = IrTestCases.Compile(CasesFile);
        return Forced(compilation, IrTestCases.FindMethod(compilation, CasesType, name), s_plain, only);
    }

    // The body of a method decided for the route, with the operators and assignments that the pass leaves in place
    // sequenced as its forms do
    private static Scene Forced(Compilation compilation, IMethodSymbol method, CppBodyProfile profile,
        BinaryOperatorKind? only = null)
    {
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var classified = front.Classified ?? throw new InvalidOperationException("Expected classified IR.");
        var context = IrDecisionTestContext.Create(compilation, classified, profile.Dialect);
        var decided = IrDecisions.Decide(classified, context);
        var sequenced = new ForcedSequencer(only).RewriteMethod(decided);
        Assert.Empty(IrSequenceInvariants.Verify(sequenced.Body));
        return new Scene(compilation, new IrBody(front, profile, decided, sequenced, context), sequenced);
    }

    // The spelling scene of the body, and the writer of the whole body into an error site table
    private sealed class Scene(Compilation compilation, IrBody body, IrMethod method)
    {
        private readonly IrCppSpellingScene _spelling = new(compilation, body);

        public IrMethod Method { get; } = method;

        public IEnumerable<IrNode> Nodes => _spelling.Nodes;

        public string Name(string name) => _spelling.Name(name);

        public T First<T>() where T : IrNode => _spelling.First<T>();

        public string Spell(IrExpression expression) => _spelling.Spell(expression);

        public void Write(ErrorSiteTable table)
        {
            using var environment = new RecordingCppEnvironment(body.Profile);
            var outputs = new IrEmissionOutputs(compilation, "Method", table, [],
                ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
            var context = new IrCppContext(environment, IrCppNames.Create(body, new TranspilerCppNameSource()),
                outputs, body, IrCppReturnForm.DeviceFunction);
            IrCppBodyWriter.Write(in context);
        }
    }

    // Sequences every operator the sequence pass can sequence and every assignment to a variable, whether or not the
    // operands interfere, with the forms of the pass
    // (only: the operators of that kind alone, and no assignment)
    private sealed class ForcedSequencer(BinaryOperatorKind? only) : IrRewriter
    {
        public override IrExpression VisitExpression(IrExpression expression)
        {
            switch (expression)
            {
                case IrBinary { Operator.Method: null, Decided.Folded: null } binary
                    when (only is null || binary.Operator.Kind == only) && TempKindOf(binary) is { } kind:
                {
                    var left = VisitExpression(binary.Left);
                    var right = VisitExpression(binary.Right);
                    return IrBinarySequencing.Apply(binary, IrSequencePlan.All(kind, kind), left, right);
                }

                case IrAssignment { IsRef: false, Target: IrVariableReference } assignment when only is null:
                    return IrAssignmentSequencing.Apply(assignment,
                        IrSequencePlan.All(IrSequenceTempKind.Reference, IrSequenceTempKind.ConvertedValue),
                        VisitExpression);
                default:
                    return base.VisitExpression(expression);
            }
        }

        // What the pass puts in the temporaries of the operator; null for a shift that keeps its order
        private static IrSequenceTempKind? TempKindOf(IrBinary binary)
        {
            var decided = binary.Decided;
            if (decided.FloatingRemainder is not null)
            {
                return IrSequenceTempKind.ConvertedValue;
            }

            var isShift = binary.Operator.Kind is BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift or
                BinaryOperatorKind.UnsignedRightShift;
            return decided.Helper is not null || !isShift ? IrSequenceTempKind.Value : null;
        }
    }
}
