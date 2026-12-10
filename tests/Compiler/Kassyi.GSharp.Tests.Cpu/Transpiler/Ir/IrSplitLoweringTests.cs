#nullable enable
using Kassyi.GSharp.Compiler;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Building;
using Kassyi.GSharp.Compiler.Ir.Classifying;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Splitting;
using Kassyi.GSharp.Compiler.Ir.Statements;
using Kassyi.GSharp.Compiler.Lowering;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Compiler.Transpiler.Managed;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the split pass of the IR as the first pass of the lowering (#1561): the syntax it writes for each form, the
/// statements it leaves to the syntax passes and why, the names it shares with them and the frame of the state
/// machine it leads to.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrSplitLoweringTests
{
    private const string Cases = "Ir/IrSplitLoweringCases.cs";
    private const string PlannerCases = "Ir/IrSpillPlannerCases.cs";
    private const string ReceiverOrderCases = "Ir/IrReceiverOrderCases.cs";
    private const string ReferenceOrderCases = "Ir/IrReferenceOrderCases.cs";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public Task HoistSplitPointsWithIr_EveryCase_WritesTheStatementsOfTheSnapshot() =>
        Verifier.Verify(Snapshot(IrSpillForm.Frame, Cases, PlannerCases), "cs")
            .UseFastHashSnapshotName(nameof(HoistSplitPointsWithIr_EveryCase_WritesTheStatementsOfTheSnapshot));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public Task HoistSplitPointsWithIr_ReceiverBeforeASplit_WritesTheReceiverBeforeTheOperandsAfterIt() =>
        Verifier.Verify(Snapshot(IrSpillForm.Frame, ReceiverOrderCases), "cs")
            .UseFastHashSnapshotName(
                nameof(HoistSplitPointsWithIr_ReceiverBeforeASplit_WritesTheReceiverBeforeTheOperandsAfterIt));

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Rewrite_CallTheSyntaxSplitsButTheIrDoesNot_LeavesTheStatementToTheSyntaxPasses()
    {
        var (body, symbol, model) = Method("EarlierArgumentOfACallThatDoesNotSplit");
        var prepared = AstLoweringPipeline.Prepare(body, false, model);
        var pair = Invocation(prepared, "Pair");
        var annotated = prepared.ReplaceNode(pair,
            pair.WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.SuspendingCallAnnotationKind)));

        var (asIs, asIsOutcomes) = Rewrite(body, symbol, model, prepared);
        var (mismatched, outcomes) = Rewrite(body, symbol, model, annotated);

        Assert.True(Assert.Single(asIsOutcomes).IsLowered);
        Assert.Equal(IrSpillApplySkip.SplitAnnotationMismatch, Assert.Single(outcomes).Skip);
        Assert.NotEqual(asIs.Statements.Count, mismatched.Statements.Count);
        Assert.DoesNotContain(mismatched.DescendantNodes(),
            static node => node.HasAnnotations(LoweringAnnotations.IrLoweredAnnotationKind));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Rewrite_SplitOfTheIrWithoutItsAnnotation_LeavesTheStatementToTheSyntaxPasses()
    {
        var (body, symbol, model) = Method("TwoSplitStatements");
        var prepared = AstLoweringPipeline.Prepare(body, false, model);
        var first = Invocation(prepared, "Suspend");
        var unannotated = prepared.ReplaceNode(first,
            first.WithoutAnnotations(LoweringAnnotations.SuspendingCallAnnotationKind));

        var (_, outcomes) = Rewrite(body, symbol, model, unannotated);

        Assert.Collection(outcomes,
            static outcome => Assert.Equal(IrSpillApplySkip.SplitAnnotationMismatch, outcome.Skip),
            static outcome => Assert.True(outcome.IsLowered));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Rewrite_PreparedStatementNotTheSource_LeavesItToTheSyntaxPasses()
    {
        var (body, symbol, model) = Method("TwoSplitStatements");
        var prepared = AstLoweringPipeline.Prepare(body, false, model);
        var index = prepared.DescendantNodes()
            .OfType<LiteralExpressionSyntax>()
            .First(static literal => literal.Token.ValueText == "0");
        var changed = prepared.ReplaceNode(index,
            index.WithToken(SyntaxFactory.Literal(5)).WithTriviaFrom(index));

        var (_, outcomes) = Rewrite(body, symbol, model, changed);

        Assert.Collection(outcomes,
            static outcome => Assert.Equal(IrSpillApplySkip.PreparedSyntaxDiffers, outcome.Skip),
            static outcome => Assert.True(outcome.IsLowered));
    }

    // A lambda of the list declares a local of the name of the out variable, which C# lets shadow it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HoistSplitPointsWithIr_OutVariableNameDeclaredAgainByALambda_DeclaresItAtTheHeadOfTheStatement()
    {
        var (body, symbol, model) = Method("OutDeclarationNameShadowedByALambdaLocal", ReceiverOrderCases);

        var hoisted = AstLoweringPipeline.HoistSplitPointsWithIr(body, false, model, symbol, out var outcomes);

        Assert.True(Assert.Single(outcomes).IsLowered);
        var declaration = Assert.IsType<LocalDeclarationStatementSyntax>(hoisted.Statements[2]);
        Assert.Equal("y", Assert.Single(declaration.Declaration.Variables).Identifier.ValueText);
    }

    // The pass never hands the printer a statement under a label (it descends into blocks and ifs only), so the printer
    // is driven directly: the same statement prints in a block and is declined under a label, where the block it would
    // write for the out variable changes the scope of the statements after the label
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TryPrint_OutVariableOfAStatementUnderALabel_LeavesItToTheSyntaxPasses(bool underALabel, bool printed)
    {
        var (body, symbol, model) = Method("OutDeclarationReadByLaterArguments", ReceiverOrderCases);
        var prepared = AstLoweringPipeline.Prepare(body, false, model);
        var statements = IrSplitStatements.TryCreate(model, symbol, body, prepared) ??
                         throw new InvalidOperationException("No plan for the case.");
        var statement = prepared.Statements.Single();
        var source = IrSyntaxIndex.OriginalSpanOf(statement, statements.TreeOrdinal) ??
                     throw new InvalidOperationException("No source span for the statement.");
        Assert.True(statements.TryGetPlanned(source, out var irStatements));
        var plan = Assert.Single(irStatements.Select(irStatement =>
            statements.TryGetPlan(irStatement, out var found) ? found : null).OfType<IrStatementSpillPlan>());
        Assert.True(IrSpillRewriter.Apply(plan).TryGetLowered(out var lowered));
        var target = underALabel
            ? prepared.ReplaceNode(statement, SyntaxFactory.LabeledStatement("L", statement))
                .DescendantNodes()
                .OfType<LabeledStatementSyntax>()
                .Single()
                .Statement
            : prepared.Statements.Single();
        var printer = new IrLoweredSyntaxPrinter(IrSyntaxIndex.Build(target, statements.TreeOrdinal),
            new LoweringTempNames(), model.Compilation);
        var output = ImmutableArray.CreateBuilder<StatementSyntax>();

        var result = printer.TryPrint(lowered, target, output, out _);

        Assert.Equal(printed, result);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void HoistSplitPointsWithIr_OutVariableNameDeclaredOnce_DeclaresItAtTheHeadOfTheStatement()
    {
        var (body, symbol, model) = Method("OutDeclarationReadByLaterArguments", ReceiverOrderCases);

        var hoisted = AstLoweringPipeline.HoistSplitPointsWithIr(body, false, model, symbol, out var outcomes);

        Assert.True(Assert.Single(outcomes).IsLowered);
        var first = Assert.IsType<LocalDeclarationStatementSyntax>(hoisted.Statements[0]);
        Assert.Equal("x", Assert.Single(first.Declaration.Variables).Identifier.ValueText);
    }

    // The statement the printer declares the out variable before is attached to the prepared body in every position
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OutDeclarationInAnExpressionBody")]
    [InlineData("OutDeclarationInABranchWithoutBraces")]
    [InlineData("OutDeclarationInABranchBesideALocalOfTheName")]
    [InlineData("OutDeclarationInAConditionalArgument")]
    public void HoistSplitPointsWithIr_OutVariableInAnyStatementPosition_IsWrittenByTheIr(string name)
    {
        var (body, symbol, model) = Method(name, ReceiverOrderCases);

        AstLoweringPipeline.HoistSplitPointsWithIr(body, name == "OutDeclarationInAnExpressionBody", model, symbol,
            out var outcomes);

        Assert.NotEmpty(outcomes);
        Assert.All(outcomes, static outcome => Assert.True(outcome.IsLowered));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public Task HoistSplitPointsWithIr_ReferenceOnTheStack_WritesTheReferenceBeforeTheOperandsAfterIt() =>
        Verifier.Verify(Snapshot(IrSpillForm.Stack, ReferenceOrderCases), "cs")
            .UseFastHashSnapshotName(
                nameof(HoistSplitPointsWithIr_ReferenceOnTheStack_WritesTheReferenceBeforeTheOperandsAfterIt));

    // The frame of the state machine holds no reference: the same statements stay as the syntax passes write them
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public Task HoistSplitPointsWithIr_ReferenceOnTheFrame_LeavesTheStatementsToTheSyntaxPasses() =>
        Verifier.Verify(Snapshot(IrSpillForm.Frame, ReferenceOrderCases), "cs")
            .UseFastHashSnapshotName(
                nameof(HoistSplitPointsWithIr_ReferenceOnTheFrame_LeavesTheStatementsToTheSyntaxPasses));

    // The state machine keeps the temporaries of a plan in its frame, which holds no reference: no kernel of the cases
    // gets a reference temporary there
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Lower_ReferenceCasesOnTheStateMachine_WriteNoReferenceTemporary()
    {
        var lowered = 0;
        foreach (var (declaration, model) in Declarations(ReferenceOrderCases))
        {
            var symbol = model.GetDeclaredSymbol(declaration) ??
                         throw new InvalidOperationException("A method of the cases has no symbol.");
            if (!IsKernel(symbol))
            {
                continue;
            }

            var machine = AstLoweringPipeline.Lower(declaration, model, symbol, isDeviceFunction: false);

            Assert.DoesNotContain(machine.LoweredBody.DescendantNodes(), static node => node is RefTypeSyntax);
            lowered++;
        }

        Assert.NotEqual(0, lowered);
    }

    // The stack keeps a reference in a local of the body: the kernels that select a location by a call get one
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("RefCallTarget")]
    [InlineData("RefCallFieldTarget")]
    [InlineData("RefCallFieldArgument")]
    [InlineData("RefCallCompoundTarget")]
    [InlineData("InlineArrayElementArgument")]
    [InlineData("RefPropertyArgument")]
    [InlineData("RefIndexerArgument")]
    [InlineData("RefReadOnlyCallArgument")]
    [InlineData("RefCallTargetInABranch")]
    public void LowerForStack_ReferenceCases_DeclareAReferenceLocal(string name)
    {
        var (declaration, model) = Declarations(ReferenceOrderCases)
            .Single(found => found.Declaration.Identifier.ValueText == name);
        var symbol = model.GetDeclaredSymbol(declaration) ??
                     throw new InvalidOperationException("A method of the cases has no symbol.");

        var body = AstLoweringPipeline.LowerForStack(declaration, model, symbol, isDeviceFunction: false).Body;

        Assert.Contains(body.DescendantNodes(), static node => node is RefTypeSyntax);
    }

    // The C++ writer dereferences a reference that has no symbol by this marker: every name of one, a store included,
    // carries it
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("RefCallTarget")]
    [InlineData("RefCallCompoundTarget")]
    [InlineData("RefCallFieldArgument")]
    [InlineData("InlineArrayElementArgument")]
    [InlineData("RefCallTargetInABranch")]
    public void LowerForStack_ReferenceCases_MarkEveryNameOfTheReference(string name)
    {
        var (declaration, model) = Declarations(ReferenceOrderCases)
            .Single(found => found.Declaration.Identifier.ValueText == name);
        var symbol = model.GetDeclaredSymbol(declaration) ??
                     throw new InvalidOperationException("A method of the cases has no symbol.");

        var body = AstLoweringPipeline.LowerForStack(declaration, model, symbol, isDeviceFunction: false).Body;

        var names = body.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Where(static node => node.Identifier.ValueText.StartsWith("__gsharp_ref_temp_", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(names);
        Assert.All(names, static node => Assert.True(RefLocals.IsCompilerMade(node), node.Parent?.ToString()));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HoistSplitPointsWithIr_OperandWithoutANaturalType_LeavesItToTheSyntaxPasses()
    {
        var (body, symbol, model) = Method("OperandWithoutNaturalType");

        AstLoweringPipeline.HoistSplitPointsWithIr(body, false, model, symbol, out var outcomes);

        Assert.Equal(IrSpillApplySkip.NoNaturalType, Assert.Single(outcomes).Skip);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void HoistSplitPointsWithIr_OperandInsideACheckedExpression_LeavesItToTheSyntaxPasses()
    {
        var (body, symbol, model) = Method("IndexCheckedArithmetic", PlannerCases);

        AstLoweringPipeline.HoistSplitPointsWithIr(body, false, model, symbol, out var outcomes);

        Assert.Equal(IrSpillApplySkip.OverflowContextOperand, Assert.Single(outcomes).Skip);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("TwoSplitStatements")]
    [InlineData("MixedIrAndLoopSplits")]
    public void HoistSplitPointsWithIr_SeveralStatementsWithTemporaries_GiveEveryTemporaryItsOwnName(string kernel)
    {
        var (body, symbol, model) = Method(kernel);

        var hoisted = AstLoweringPipeline.HoistSplitPointsWithIr(body, false, model, symbol, out var outcomes);

        var names = hoisted.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Select(static declarator => declarator.Identifier.ValueText)
            .Where(static name => name.StartsWith("__gsharp_", StringComparison.Ordinal))
            .ToArray();
        Assert.Contains(outcomes, static outcome => outcome.IsLowered);
        Assert.True(names.Length >= 4, $"Only {names.Length} temporaries: {string.Join(", ", names)}");
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Lower_CheckOfAnElementBeforeASplit_KeepsItsTemporaryOutOfTheFrame()
    {
        var (body, symbol, model) = Method("CheckOfAFieldTarget");
        AstLoweringPipeline.HoistSplitPointsWithIr(body, false, model, symbol, out var outcomes);
        var check = Assert.Single(Assert.Single(outcomes).Printed.OfType<BlockSyntax>());
        var checkName = Assert.Single(check.DescendantNodes().OfType<VariableDeclaratorSyntax>()).Identifier.ValueText;

        var lowered = AstLoweringPipeline.Lower(
            body.Parent as MethodDeclarationSyntax ?? throw new InvalidOperationException("No method."),
            model,
            symbol,
            isDeviceFunction: false
        );

        var fields = lowered.ContextFields.Select(static field => field.Identifier.ValueText).ToArray();
        var (localInits, regularFields, _, _, _) =
            ManagedContextFields.ProcessContextFields(lowered.ContextFields, model, symbol.Name, lowered.LoweredBody);
        var managedFields = localInits.Concat(regularFields)
            .Select(static field => field.Declarator.Identifier.ValueText)
            .ToArray();
        Assert.StartsWith(GSharpInternalNames.Lowering.ArgumentTempPrefix, checkName, StringComparison.Ordinal);
        Assert.Contains(fields, static name => name.StartsWith(GSharpInternalNames.Lowering.CallTempPrefix,
            StringComparison.Ordinal));
        Assert.DoesNotContain(checkName, fields);
        Assert.DoesNotContain(checkName, managedFields);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Apply_OperandWithoutSyntaxOfItsOwnBeforeASplit_IsSkipped()
    {
        var plan = PlanOfCase("EarlierArgumentOfACallThatDoesNotSplit");
        var spilled = (IrSpillValue)plan.Steps[0];
        var synthesized = new IrDefaultValue(spilled.Node.Type, IrCategory.Value, spilled.Node.Source.AsSynthesized());

        var application = IrSpillRewriter.Apply(new IrStatementSpillPlan(plan.Statement, plan.Fallback,
            plan.Steps.SetItem(0, spilled with { Node = synthesized })));

        Assert.Equal(IrSpillApplySkip.SynthesizedOperand, application.Skip);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Apply_ImplicitBuiltInConversionBeforeASplit_IsWritten()
    {
        var plan = PlanOfCase("EarlierArgumentOfACallThatDoesNotSplit");
        var spilled = (IrSpillValue)plan.Steps[0];
        var conversion = new IrConversion(spilled.Node,
            new IrOperator<IrConversionKind>(IrConversionKind.Numeric, null, false), true, spilled.Node.Type,
            IrCategory.Value, default, spilled.Node.Source.AsSynthesized());

        var application = IrSpillRewriter.Apply(new IrStatementSpillPlan(plan.Statement, plan.Fallback,
            plan.Steps.SetItem(0, spilled with { Node = conversion })));

        Assert.Equal(IrSpillApplySkip.None, application.Skip);
    }

    // The statements the split pass writes for every method of the cases files, one section each
    private static string Snapshot(IrSpillForm form, params string[] files)
    {
        var sections = new List<string>();
        foreach (var (declaration, model) in files.SelectMany(static file => Declarations(file)))
        {
            var tree = declaration.SyntaxTree;
            var symbol = model.GetDeclaredSymbol(declaration) ??
                         throw new InvalidOperationException("A method of the cases has no symbol.");
            var body = (CSharpSyntaxNode?)declaration.Body ?? declaration.ExpressionBody;
            if (body is null)
            {
                continue;
            }

            var hoisted = AstLoweringPipeline.HoistSplitPointsWithIr(body, !symbol.ReturnsVoid, model, symbol,
                out var outcomes, form);
            if (outcomes.Count == 0)
            {
                continue;
            }

            var text = tree.GetText();
            var header = string.Join("\n", outcomes.Select(outcome =>
                $"    // {IrSpillTrace.Squeeze(text.ToString(outcome.Source))} -> {Describe(outcome)}"));
#pragma warning disable RS0030 // The .verified.cs snapshot is the text of the lowered tree
            var formatted = hoisted.NormalizeWhitespace().ToFullString();
#pragma warning restore RS0030
            sections.Add($"{header}\n    public void {symbol.Name}()\n{formatted}");
        }

        var snapshot = "public class IrSplitLowering_Snapshot\n{\n" + string.Join("\n\n", sections) + "\n}\n";
        return snapshot;
    }

    private static bool IsKernel(IMethodSymbol symbol) =>
        symbol.GetAttributes().Any(static attribute => attribute.AttributeClass?.Name == "GpuKernelAttribute");

    private static string Describe(IrSplitLoweringOutcome outcome) =>
        outcome.IsLowered ? "written by the IR"
        : outcome.Fallback != IrSpillFallback.None ? "fallback " + outcome.Fallback
        : "skip " + outcome.Skip;

    private static (CSharpSyntaxNode Body, IMethodSymbol Symbol, SemanticModel Model) Method(string name,
        string file = Cases)
    {
        var compilation = IrTestCases.Compile(file);
        var tree = CasesTree(compilation);
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name);
        var body = (CSharpSyntaxNode?)declaration.Body ?? declaration.ExpressionBody ??
                   throw new InvalidOperationException($"{name} has no body.");
        var symbol = model.GetDeclaredSymbol(declaration) ??
                     throw new InvalidOperationException($"{name} has no symbol.");
        return (body, symbol, model);
    }

    private static IEnumerable<(MethodDeclarationSyntax Declaration, SemanticModel Model)> Declarations(string file)
    {
        var compilation = IrTestCases.Compile(file);
        var tree = CasesTree(compilation);
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Select(declaration => (declaration, model));
    }

    // The tree of the cases file in its compilation, the one that declares the kernels
    private static SyntaxTree CasesTree(Compilation compilation) =>
        compilation.SyntaxTrees.Single(static tree => tree.GetRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Any(static type => type.Identifier.ValueText == "Cases"));

    private static IrStatementSpillPlan PlanOfCase(string name)
    {
        var (_, symbol, model) = Method(name);
        var built = IrBuilder.TryBuild(symbol, model.Compilation, CancellationToken.None) ??
                    throw new InvalidOperationException($"No IR for {name}.");
        return IrSpillPlanner.Plan(IrClassifier.Classify(built, model.Compilation), model.Compilation)
            .Statements
            .Single(static plan => plan.Fallback == IrSpillFallback.None && plan.Statement is IrExpressionStatement);
    }

    private static InvocationExpressionSyntax Invocation(BlockSyntax block, string name) =>
        block.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .First(invocation => invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: var callee } &&
                                 callee == name);

    private static (BlockSyntax Block, IReadOnlyList<IrSplitLoweringOutcome> Outcomes) Rewrite(
        CSharpSyntaxNode body, IMethodSymbol symbol, SemanticModel model, BlockSyntax prepared)
    {
        var pass = new IrSplitLoweringPass(model, symbol, body, new LoweringTempNames());
        return (pass.Rewrite(prepared), pass.Outcomes);
    }
}
