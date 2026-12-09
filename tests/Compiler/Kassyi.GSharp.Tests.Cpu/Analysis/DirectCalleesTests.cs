#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// The direct callees of a function include the <c>Add</c> that C# calls for each element of a collection expression,
/// and a generic function names it for its type arguments (#1984).
/// </summary>
[Category(TestCategory.Compiler)]
public class DirectCalleesTests
{
    private const string TestCase = "Analysis/DirectCalleeCollectionCases.cs";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Of_CollectionExpressionOfAStructWithAdd_ListsTheAddOnceForEachElement()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));
        var fill = GetFill(compilation);

        var callees = DirectCallees.Of([GetBody(fill)], TypeArgumentMap.None, compilation);

        Assert.Equal(["Add", "Add"], callees.Select(static c => c.Callee.Name).ToArray());
    }

    // Fill<int> runs Bag<int>.Add: the callee carries the type argument of the function, not its parameter T
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_GenericFunctionBuiltForInt_ListsTheAddOfTheClosedStruct()
    {
        var compilation = RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));
        var fill = GetFill(compilation);
        var closed = fill.Construct(compilation.GetSpecialType(SpecialType.System_Int32));

        var callees = DirectCallees.Of([GetBody(fill)], TypeArgumentMap.Of(closed), compilation);

        Assert.Equal(2, callees.Length);
        Assert.All(
            callees,
            static c => Assert.Equal(SpecialType.System_Int32, c.Callee.ContainingType.TypeArguments.Single().SpecialType));
    }

    private static IMethodSymbol GetFill(Compilation compilation) =>
        compilation.GetTypeByMetadataName("DirectCalleeCases.Callers")?.GetMembers("Fill").OfType<IMethodSymbol>().Single() ??
        throw new InvalidOperationException("Callers.Fill not found.");

    private static SyntaxNode GetBody(IMethodSymbol method) =>
        method.DeclaringSyntaxReferences.Single().GetSyntax() is MethodDeclarationSyntax { Body: { } body }
            ? body
            : throw new InvalidOperationException("The function has no body.");
}
