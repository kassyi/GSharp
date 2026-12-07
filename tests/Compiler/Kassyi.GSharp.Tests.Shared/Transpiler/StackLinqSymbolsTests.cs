#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Semantics;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>Which symbols <see cref="StackLinqSymbols"/> takes for the StackLinq library.</summary>
[Category(TestCategory.Compiler)]
public class StackLinqSymbolsTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsStackLinqType_TypeInKassyiZeroAllocLinq_IsTrue()
    {
        var type = GetType("Kassyi.ZeroAlloc.Linq.LookalikeProbe");

        Assert.True(StackLinqSymbols.IsStackLinqType(type));
        Assert.True(StackLinqSymbols.IsStackLinqMethod(type.GetMembers("Count").OfType<IMethodSymbol>().Single()));
        Assert.True(StackLinqSymbols.IsStackLinqNamespace(type.ContainingNamespace));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsStackLinqType_SameNamesNestedInAnotherNamespace_IsFalse()
    {
        var type = GetType("App.Kassyi.ZeroAlloc.Linq.LookalikeProbe");

        Assert.False(StackLinqSymbols.IsStackLinqType(type));
        Assert.False(StackLinqSymbols.IsStackLinqMethod(type.GetMembers("Count").OfType<IMethodSymbol>().Single()));
        Assert.False(StackLinqSymbols.IsStackLinqNamespace(type.ContainingNamespace));
    }

    private static INamedTypeSymbol GetType(string metadataName)
    {
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext("Transpiler/StackLinqLookalikeNamespaces.cs");
        var type = compilation.GetTypeByMetadataName(metadataName);
        Assert.NotNull(type);
        return type;
    }
}
