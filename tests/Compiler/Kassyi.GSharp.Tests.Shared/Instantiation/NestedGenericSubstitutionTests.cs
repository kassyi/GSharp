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
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void TypeArgumentMapSubstitute_NestedTypeOfConstructedContainer_KeepsContainerArguments()
    {
        var (definition, constructed, expected) = Load();

        var result = TypeArgumentMap.Of(constructed).Substitute(definition.Parameters[0].Type);

        Assert.Equal<ISymbol?>(expected, result, SymbolEqualityComparer.Default);
    }

    private static (IMethodSymbol Definition, IMethodSymbol Constructed, INamedTypeSymbol Expected) Load()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase("Instantiation/NestedGenericSubstitution.cs"));
        var host = compilation.GetTypeByMetadataName("NestedSubstitution.Host") ??
                   throw new InvalidOperationException("Type 'Host' was not found.");
        var outer = compilation.GetTypeByMetadataName("NestedSubstitution.Outer`1") ??
                    throw new InvalidOperationException("Type 'Outer' was not found.");
        var intType = compilation.GetSpecialType(SpecialType.System_Int32);
        var stringType = compilation.GetSpecialType(SpecialType.System_String);

        // Outer<int>.Inner<string>: the container keeps int, the nested type takes the method's string
        var expected = outer.Construct(intType).GetTypeMembers("Inner").Single().Construct(stringType);
        var definition = host.GetMembers("Take").OfType<IMethodSymbol>().Single();
        return (definition, definition.Construct(stringType), expected);
    }
}
