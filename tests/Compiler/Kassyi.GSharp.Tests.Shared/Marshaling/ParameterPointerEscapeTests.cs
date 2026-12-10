#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Marshaling;
using Kassyi.GSharp.Compiler.Semantics;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Marshaling;

/// <summary>
/// Unit tests for <see cref="ParameterPointerEscape"/>: which parameters of a kernel the kernel can reach other than by
/// reading them (a pointer, a reference, or a view that it passes on).
/// </summary>
[Category(TestCategory.Compiler)]
public class ParameterPointerEscapeTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Marshaling/PointerEscapeSource.cs");

    private static bool Escapes(string method)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var type = compilation.GetTypeByMetadataName("Kassyi.GSharp.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var symbol = type.GetMembers(method).OfType<IMethodSymbol>().Single();
        var model = compilation.GetSemanticModel(symbol.DeclaringSyntaxReferences.Single().SyntaxTree);
        return ParameterPointerEscape.Escapes(symbol.Parameters[0], model);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ElementRead")]
    [InlineData("ElementCopyOfStruct")]
    [InlineData("LoopRead")]
    [InlineData("ForEachByValue")]
    [InlineData("ElementPassedByValue")]
    [InlineData("StructFieldRead")]
    [InlineData("HeldViewRead")]
    [InlineData("AutoPropertyRead")]
    [InlineData("LibraryPropertyRead")]
    [InlineData("NestedGenericCopy")]
    [InlineData("NotTheParameter")]
    public void Escapes_OnlyReadsOfThePlainValues_IsFalse(string method) => Assert.False(Escapes(method));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("PinnedSpan")]
    [InlineData("PinnedElementAddress")]
    [InlineData("PinnedStructField")]
    [InlineData("PinnedHeldView")]
    [InlineData("PassedToAFunction")]
    [InlineData("SlicedFirst")]
    [InlineData("RangeSliced")]
    [InlineData("KeptInALocal")]
    [InlineData("ReferenceToElement")]
    [InlineData("RefArgument")]
    [InlineData("InArgument")]
    [InlineData("ForEachByReference")]
    [InlineData("MarshalReference")]
    [InlineData("StructMethodCall")]
    [InlineData("InLocalFunction")]
    [InlineData("PointerToAddressOfStruct")]
    [InlineData("StructWithPointerCopy")]
    [InlineData("PropertyWithABody")]
    [InlineData("PartialPropertyWithABody")]
    [InlineData("CopyOfGrowingStruct")]
    [InlineData("CopyOfStructThroughATypeArgument")]
    [InlineData("ExpressionBodiedProperty")]
    [InlineData("IndexerOfTheUser")]
    [InlineData("EnumeratorOfTheUser")]
    [InlineData("ConditionalAccess")]
    public void Escapes_PointerReferenceOrPassedOnView_IsTrue(string method) => Assert.True(Escapes(method));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Escapes_WithoutASemanticModel_IsTrue()
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var type = compilation.GetTypeByMetadataName("Kassyi.GSharp.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var symbol = type.GetMembers("ElementRead").OfType<IMethodSymbol>().Single();

        Assert.True(ParameterPointerEscape.Escapes(symbol.Parameters[0], null));
    }

    // The classification that reads the kernel's syntax tree plans the same race ranges as the one without a model
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ElementRead", false)]
    [InlineData("PinnedSpan", true)]
    public void Classify_WithASemanticModel_PlansTheRaceRangeAndTheEscape(string method, bool escapes)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var type = compilation.GetTypeByMetadataName("Kassyi.GSharp.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var symbol = type.GetMembers(method).OfType<IMethodSymbol>().Single();
        var model = compilation.GetSemanticModel(symbol.DeclaringSyntaxReferences.Single().SyntaxTree);

        var shape = KernelParameterShape.Classify(symbol.Parameters[0], model);

        Assert.Equal(RaceRangeKind.Span, shape.RaceRange);
        Assert.Equal(escapes, shape.PointerEscapes);
        Assert.Equal(RaceRangeKind.Span, KernelParameterShape.Classify(symbol.Parameters[0]).RaceRange);
        Assert.True(KernelParameterShape.Classify(symbol.Parameters[0]).PointerEscapes);
    }
}
