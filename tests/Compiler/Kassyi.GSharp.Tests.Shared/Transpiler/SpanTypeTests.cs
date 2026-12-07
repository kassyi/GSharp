#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Extensions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>Which types <see cref="SymbolExtensions.IsSpanOrReadOnlySpan"/> takes for the BCL span types.</summary>
[Category(TestCategory.Compiler)]
public class SpanTypeTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Real")]
    [InlineData("RealReadOnly")]
    public void IsSpanOrReadOnlySpan_BclSpanType_IsTrue(string field)
    {
        Assert.True(GetFieldType(field).IsSpanOrReadOnlySpan());
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("TwoArguments")]
    [InlineData("NoArguments")]
    public void IsSpanOrReadOnlySpan_SameNameWithOtherArity_IsFalse(string field)
    {
        Assert.False(GetFieldType(field).IsSpanOrReadOnlySpan());
    }

    private static ITypeSymbol GetFieldType(string field)
    {
        var (compilation, _, _) = RoslynTestUtility.GetTestCaseContext("Transpiler/SpanLookalikeTypes.cs");
        var probe = compilation.GetTypeByMetadataName("App.SpanProbe");
        Assert.NotNull(probe);
        return probe.GetMembers(field).OfType<IFieldSymbol>().Single().Type;
    }
}
