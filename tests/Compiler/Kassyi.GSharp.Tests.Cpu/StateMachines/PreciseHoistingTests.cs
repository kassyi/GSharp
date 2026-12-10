using System;
using System.IO;
using System.Linq;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Compiler.Lowering;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Generators.StateMachines;

/// <summary>
/// Tier 2 tests for which declarations <see cref="ContextHoister"/> moves into the context (#405): with a semantic
/// model, each declaration is hoisted on its own, so a local that shares its name with a hoisted one but does not live
/// across a barrier stays a local.
/// </summary>
[Category(TestCategory.Compiler)]
public class PreciseHoistingTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Hoist_SiblingLocalThatDoesNotCrossBarrier_StaysLocal()
    {
        var (lowered, model, method) = Lower(withModel: true);

        Assert.Equal(["t = ThreadIndex.X", "y = 2", "z = 3", "z = 4"], DescribeContextFields(lowered));

        var firstY = method.DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .First(static d => d.Identifier.ValueText == "y");
        var firstYSymbol = model.GetDeclaredSymbol<ILocalSymbol>(firstY)
                           ?? throw new InvalidOperationException("The first 'y' has no symbol.");

        var localDeclaration = Assert.Single(
            lowered.LoweredBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
            static d => d.Identifier.ValueText == "y");
        Assert.True(localDeclaration.Initializer?.Value is LiteralExpressionSyntax lit && lit.Token.ValueText == "1");

        var plainReferences = lowered.LoweredBody.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Where(static name => name.Identifier.ValueText == "y" && !IsContextMemberName(name))
            .ToArray();
        var plainReference = Assert.Single(plainReferences);
        Assert.True(model.GetSymbol(plainReference).IsEqualTo(firstYSymbol));
    }

    // Without a semantic model declarations are keyed by name, so every declaration that shares a hoisted name moves
    // into the context and the name-keyed rewrite stays consistent
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Hoist_SiblingLocalWithoutModel_HoistsEveryDeclarationOfTheName()
    {
        var (lowered, _, _) = Lower(withModel: false);

        Assert.Equal(["t = ThreadIndex.X", "y = 1", "y = 2", "z = 3", "z = 4"], DescribeContextFields(lowered));
    }

    // The pointer of a fixed statement lives to the end of that statement, so a barrier after it leaves it a local
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Hoist_FixedLocalBeforeBarrier_StaysLocal()
    {
        var (lowered, _, _) = Lower(withModel: true, "FixedScopeDemo.cs", "FixedThenBarrier");

        Assert.Equal(["t"], ContextFieldNames(lowered));
    }

    // A barrier inside the statement is rejected by the analyzer in a normal project; with it off, the pointer still
    // lives across the barrier and moves into the context as before
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Hoist_FixedLocalWithBarrierInside_IsStillHoisted()
    {
        var (lowered, _, _) = Lower(withModel: true, "FixedScopeDemo.cs", "FixedWithBarrierInside");

        Assert.Equal(["t", "p"], ContextFieldNames(lowered));
    }

    private static string[] ContextFieldNames(LoweredStateMachine lowered) =>
        lowered.ContextFields
            .Select(static f => f.Identifier.ValueText)
            .ToArray();

    private static string[] DescribeContextFields(LoweredStateMachine lowered) =>
        lowered.ContextFields
            .Select(static f => $"{f.Identifier.ValueText} = {f.Initializer?.Value}")
            .ToArray();

    private static bool IsContextMemberName(IdentifierNameSyntax name) =>
        name.Parent is MemberAccessExpressionSyntax access &&
        ContextLocalRewriter.IsContextPointerAccess(access) &&
        access.Name == name;

    private static (LoweredStateMachine Lowered, SemanticModel Model, MethodDeclarationSyntax Method) Lower(
        bool withModel,
        string testCase = "SiblingHoistDemo.cs",
        string? methodName = null)
    {
        var (_, tree, model) = RoslynTestUtility.GetTestCaseContext(Path.Combine("StateMachines", testCase));
        var method = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => methodName is null || m.Identifier.ValueText == methodName);

        var symbol = model.GetDeclaredSymbol<IMethodSymbol>(method);

        // Without a model the barriers are annotated by spelling (TestSyncAnnotator), as the pipeline does by symbol
        return withModel
            ? (AstLoweringPipeline.Lower(method, model, symbol, isDeviceFunction: false), model, method)
            : (AstLoweringPipeline.Lower(TestSyncAnnotator.Annotate(method), null, symbol, isDeviceFunction: false),
                model, method);
    }
}
