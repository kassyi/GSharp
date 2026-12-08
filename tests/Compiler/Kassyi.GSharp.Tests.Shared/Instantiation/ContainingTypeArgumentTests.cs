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

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("OneLevel", "App.Outer<int>.Inner<string>", "System.String")]
    [InlineData("ThreeLevels", "App.Outer<int>.Inner<long>.Deep<string>", "System.String")]
    [InlineData("ThreeLevelsMiddle", "App.Outer<int>.Inner<float>.Deep<string>", "System.Single", "System.String")]
    [InlineData("OuterChanges", "App.Outer<string>.Inner<string>", "System.String")]
    public void Substitute_NestedGenericParameter_KeepsTheContainingTypeArguments(
        string method,
        string expected,
        params string[] typeArguments)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var definition = Type(compilation, "App.Parameters").GetMembers(method).OfType<IMethodSymbol>().Single();
        var arguments = typeArguments.Select(name => (ITypeSymbol)Type(compilation, name)).ToArray();
        var map = new InstanceSymbolMap(GenericInstance.Of(definition.Construct(arguments)), compilation);

        var actual = map.Substitute(definition.Parameters[0].Type);

        Assert.Equal(expected, actual.ToDisplayString());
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

    private static INamedTypeSymbol Type(Compilation compilation, string name) =>
        compilation.GetTypeByMetadataName(name) ?? throw new InvalidOperationException($"No type '{name}'.");
}
