using Kassyi.GSharp.Compiler.Transpiler.Helpers.Calls;

namespace Kassyi.GSharp.Tests.Shared.Semantics;

/// <summary>
/// Verifies which <c>Add</c> <see cref="CollectionExpressionAdds"/> finds for each element of a collection expression
/// whose target is a struct with <c>Add</c>: the one C# binds, which Roslyn does not show.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class CollectionExpressionAddsTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Semantics/CollectionExpressionAddCases.cs");

    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(s_source);

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_InstanceAndExtensionAdd_PicksTheInstanceMethod()
    {
        var adds = Find(s_compilation, "InstanceWins");

        Assert.Equal(["InstanceAndExtension.Add(int)"], Describe(adds));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_OverloadedAdd_PicksTheOverloadOfEachElement()
    {
        var adds = Find(s_compilation, "OverloadsByElement");

        Assert.Equal(["Overloaded.Add(int)", "Overloaded.Add(long)", "Overloaded.Add(int)", "Overloaded.Add(long)"],
            Describe(adds));
    }

    // A null, a default or a lambda has no type of its own: C# converts it to the iteration type, so Add(Left) is the
    // call, not an ambiguity between Add(Left) and Add(Right)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("TypelessNull", "TwoReferences.Add(Left)")]
    [InlineData("TypelessDefault", "TwoReferences.Add(Left)")]
    [InlineData("TypelessLambda", "Lambdas.Add(Func<int, int>)")]
    public void Find_ElementWithoutAType_PicksTheAddOfTheIterationType(string method, string expected)
    {
        var adds = Find(s_compilation, method);

        Assert.Equal([expected], Describe(adds));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_NestedCollectionExpressions_PickTheAddOfTheIterationType()
    {
        var adds = Find(s_compilation, "NestedCollection");

        Assert.Equal(["Outer.Add(Inner)", "Outer.Add(Inner)"], Describe(adds));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_GenericAdd_ReturnsTheConstructedMethod()
    {
        var adds = Find(s_compilation, "GenericAdd");

        Assert.Equal(["Generic.Add<int>(int)", "Generic.Add<double>(double)"], Describe(adds));
    }

    // A spread element stands for one item of its element type: [..items, ..window, 1] calls Add(int) for each item
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_SpreadElements_PickTheAddOfTheItemType()
    {
        var adds = Find(s_compilation, "SpreadItems");

        Assert.Equal(["Overloaded.Add(int)", "Overloaded.Add(int)", "Overloaded.Add(int)"], Describe(adds));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_StorageTarget_FindsNoAdd()
    {
        var adds = Find(s_compilation, "ArrayTarget");

        Assert.Equal([null], Describe(adds));
    }

    // The compiler is not asked for a collection expression that C# rejects, but the result must not throw
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_RefParameterAdd_IsACSharpErrorAndFindsNoAdd()
    {
        var (syntax, model) = Locate(s_compilation, "RefParameter");

        Assert.Contains(model.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal([null], Describe(CollectionExpressionAdds.Find(syntax, model)));
    }

    // Roslyn binds an Add that is [Conditional]; the call is removed in the IL, which G# does not do
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_ConditionalAdd_FindsTheMethodRoslynBinds()
    {
        var adds = Find(s_compilation, "ConditionalAdd");

        Assert.Equal(["Conditional.Add(int)"], Describe(adds));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_TwiceOnOneCompilation_ReturnsTheCachedResult()
    {
        var (syntax, model) = Locate(s_compilation, "OverloadsByElement");

        var first = CollectionExpressionAdds.Find(syntax, model);
        var second = CollectionExpressionAdds.Find(syntax, model);

        Assert.True(first.Equals(second));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_AnotherCompilationOfTheSameSource_BindsAgain()
    {
        var other = RoslynTestUtility.CreateCompilation(s_source);
        var (syntax, model) = Locate(s_compilation, "OverloadsByElement");
        var (otherSyntax, otherModel) = Locate(other, "OverloadsByElement");

        var first = CollectionExpressionAdds.Find(syntax, model);
        var second = CollectionExpressionAdds.Find(otherSyntax, otherModel);

        Assert.False(first.Equals(second));
        Assert.Equal(Describe(first), Describe(second));
    }

    private static ImmutableArray<IMethodSymbol?> Find(Compilation compilation, string method)
    {
        var (syntax, model) = Locate(compilation, method);
        return CollectionExpressionAdds.Find(syntax, model);
    }

    // The first collection expression in the body of the method of Cases
    private static (CollectionExpressionSyntax Syntax, SemanticModel Model) Locate(Compilation compilation, string method)
    {
        var tree = compilation.SyntaxTrees.Single();
        var declaration = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == method);
        var syntax = declaration.DescendantNodes().OfType<CollectionExpressionSyntax>().First();
        return (syntax, compilation.GetSemanticModel(tree));
    }

    private static string?[] Describe(ImmutableArray<IMethodSymbol?> adds) =>
        adds.Select(static add => add is null ? null : $"{add.ContainingType.Name}.{add.Name}{TypeArguments(add)}({Parameters(add)})")
            .ToArray();

    private static string TypeArguments(IMethodSymbol add) =>
        add.TypeArguments.Length == 0 ? string.Empty : $"<{string.Join(", ", add.TypeArguments.Select(Short))}>";

    private static string Parameters(IMethodSymbol add) => string.Join(", ", add.Parameters.Select(p => Short(p.Type)));

    private static string Short(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
}
