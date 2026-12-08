#nullable enable

using Kassyi.GSharp.Compiler.Analysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Instantiation;

/// <summary>
/// Substituting the type arguments of a generic type nested in a constructed generic type: the containing type keeps its
/// own arguments, by the map that reads the generic structs of a kernel.
/// </summary>
[Category(TestCategory.Compiler)]
public class NestedGenericSubstitutionTests
{
    private const string Expected = "NestedSubstitution.Outer<int>.Inner<string>";

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TypeArgumentMapSubstitute_NestedTypeOfConstructedContainer_KeepsContainerArguments()
    {
        var (definition, constructed) = Load();

        var result = TypeArgumentMap.Of(constructed).Substitute(definition.Parameters[0].Type);

        Assert.Equal(Expected, result.ToDisplayString());
    }

    private static (IMethodSymbol Definition, IMethodSymbol Constructed) Load()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Instantiation/NestedGenericSubstitution.cs"));
        var host = compilation.GetTypeByMetadataName("NestedSubstitution.Host") ??
                   throw new InvalidOperationException("Type 'Host' was not found.");
        var definition = host.GetMembers("Take").OfType<IMethodSymbol>().Single();
        var constructed = definition.Construct(compilation.GetSpecialType(SpecialType.System_String));
        return (definition, constructed);
    }
}
