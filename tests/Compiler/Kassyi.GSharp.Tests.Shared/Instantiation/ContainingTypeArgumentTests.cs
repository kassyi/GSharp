#nullable enable

using Kassyi.GSharp.Compiler.Instantiation;

namespace Kassyi.GSharp.Tests.Shared.Instantiation;

/// <summary>
/// Substituting a nested generic type whose containing type has arguments of its own (<c>Outer&lt;int&gt;.Inner&lt;V&gt;</c>):
/// the containing type keeps them when only the inner arguments change.
/// </summary>
[Category(TestCategory.Compiler)]
public class ContainingTypeArgumentTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Instantiation/ContainingTypeArguments.cs");

    // The method's type arguments, then the expected argument of each level of the nested type, outermost first
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OneLevel", "System.String", null, "System.Int32", "System.String")]
    [InlineData("ThreeLevels", "System.String", null, "System.Int32", "System.Int64", "System.String")]
    [InlineData("ThreeLevelsMiddle", "System.Single", "System.String", "System.Int32", "System.Single", "System.String")]
    [InlineData("OuterChanges", "System.String", null, "System.String", "System.String")]
    [InlineData("OuterOnlyChanges", "System.String", null, "System.String", "System.Int64", "System.Int32")]
    public void Substitute_NestedGenericParameter_KeepsTheContainingTypeArguments(
        string method,
        string firstArgument,
        string? secondArgument,
        params string[] expectedLevels)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var definition = Type(compilation, "App.Parameters").GetMembers(method).OfType<IMethodSymbol>().Single();
        ITypeSymbol[] arguments = secondArgument is null
            ? [Type(compilation, firstArgument)]
            : [Type(compilation, firstArgument), Type(compilation, secondArgument)];
        var map = new InstanceSymbolMap(GenericInstance.Of(definition.Construct(arguments)), compilation);

        var actual = map.Substitute(definition.Parameters[0].Type);

        var expected = Nested(compilation, expectedLevels);
        Assert.True(
            SymbolEqualityComparer.Default.Equals(expected, actual),
            $"Expected {expected}, got {actual}.");
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OneLevel")]
    [InlineData("ThreeLevels")]
    [InlineData("OuterChanges")]
    public void Create_NestedGenericParameter_GivesAFaithfulCopy(string method)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source)
            .WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        var (copy, _) = GenericCopyTestSupport.CreateCopy(
            compilation, method, compilation.GetSpecialType(SpecialType.System_Single));

        Assert.True(copy.IsFaithful, GenericCopyTestSupport.Describe(copy));
    }

    // Outer<levels[0]>.Inner<levels[1]>.Deep<levels[2]>, as deep as levels goes
    private static INamedTypeSymbol Nested(Compilation compilation, string[] levels)
    {
        string[] names = ["Inner", "Deep"];
        var type = Type(compilation, "App.Outer`1").Construct(Type(compilation, levels[0]));
        for (int i = 1; i < levels.Length; i++)
        {
            type = type.GetTypeMembers(names[i - 1]).Single().Construct(Type(compilation, levels[i]));
        }

        return type;
    }

    private static INamedTypeSymbol Type(Compilation compilation, string name) =>
        compilation.GetTypeByMetadataName(name) ?? throw new InvalidOperationException($"No type '{name}'.");
}
