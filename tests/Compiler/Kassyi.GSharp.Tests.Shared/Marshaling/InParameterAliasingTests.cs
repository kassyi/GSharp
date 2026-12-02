#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Semantics;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Marshaling;

/// <summary>
/// Unit tests for <see cref="InParameterAliasing"/>: which <c>in</c> parameters of a kernel another argument may write
/// the memory of, with the argument and the region type that make it so.
/// </summary>
[Category(TestCategory.Compiler)]
public class InParameterAliasingTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Marshaling/InParameterAliasingSource.cs");

    private static IMethodSymbol Kernel(string name)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var type = compilation.GetTypeByMetadataName("Kassyi.GSharp.Tests.Shared.TestCases.Marshaling.AliasKernels");
        Assert.NotNull(type);
        return type.GetMembers(name).OfType<IMethodSymbol>().Single();
    }

    private static string[] RegionNames(string kernel, int parameter) =>
        InParameterAliasing.GetWritableRegions(Kernel(kernel).Parameters[parameter])
            .Select(static region => region.Name)
            .Order()
            .ToArray();

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("RefOfOtherType", "p", "Single")]
    [InlineData("OutOfOtherType", "p", "Double")]
    [InlineData("WritableSpan", "p", "Single")]
    [InlineData("ArrayStructByValue", "p", "Int32")]
    [InlineData("ArrayStructByIn", "p", "Int32")]
    [InlineData("PointerParameter", "p", "Single")]
    [InlineData("SelfHoldingStruct", "p", "AliasSelfHolder")]
    [InlineData("RefReadOnlyBesideRef", "p", "Single")]
    public void TryFindWitness_WritableRegionBesideTheIn_NamesTheParameterAndTheRegion(
        string kernel, string other, string region)
    {
        var parameter = Kernel(kernel).Parameters[0];

        Assert.True(InParameterAliasing.IsAliasable(parameter));
        Assert.True(InParameterAliasing.TryFindWitness(parameter, out var witness, out var regionType));
        Assert.Equal(other, witness.Name);
        Assert.Equal(region, regionType.Name);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadOnlySpanOnly")]
    [InlineData("ReadOnlyArrayOnly")]
    [InlineData("ScalarStructByValue")]
    [InlineData("ReadOnlyViewField")]
    [InlineData("OnlyScalarIns")]
    [InlineData("NoOtherParameter")]
    public void IsAliasable_NoWritableRegionBesideTheIn_IsFalse(string kernel)
    {
        var parameter = Kernel(kernel).Parameters[0];

        Assert.False(InParameterAliasing.IsAliasable(parameter));
        Assert.False(InParameterAliasing.TryFindWitness(parameter, out _, out _));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsAliasable_ByValueParameter_IsFalse() =>
        Assert.False(InParameterAliasing.IsAliasable(Kernel("ByValueScalarBeside").Parameters[0]));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetWritableRegions_StructTwoLevelsDeep_ListsTheElementsOfBothArrays() =>
        Assert.Equal(["Int32", "Single"], RegionNames("ArrayStructTwoDeep", 1));

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetWritableRegions_RefParameter_ListsItsType() =>
        Assert.Equal(["Single"], RegionNames("RefOfOtherType", 1));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetWritableRegions_ReadOnlyContainers_AreEmpty()
    {
        Assert.Empty(RegionNames("ReadOnlySpanOnly", 1));
        Assert.Empty(RegionNames("ReadOnlyArrayOnly", 1));
        Assert.Empty(RegionNames("ReadOnlyViewField", 1));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetWritableRegions_StructHoldingItselfThroughAnArray_ListsEachRegionOnce() =>
        Assert.Equal(["AliasSelfHolder"], RegionNames("SelfHoldingStruct", 1));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayOverlap_AnyTwoTypes_IsTrue()
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var intType = compilation.GetSpecialType(SpecialType.System_Int32);
        var doubleType = compilation.GetSpecialType(SpecialType.System_Double);

        Assert.True(InParameterAliasing.MayOverlap(intType, doubleType));
    }
}
