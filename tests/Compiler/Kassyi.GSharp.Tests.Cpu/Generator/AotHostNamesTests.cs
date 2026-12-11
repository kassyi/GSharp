#nullable enable
using Kassyi.GSharp.Compiler.Marshaling;
using Microsoft.CodeAnalysis;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// The names that the generated host code gives to the native shadow struct of a generic struct and to its marshaling
/// methods carry the type arguments, so two constructions of one generic struct never share a name.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class AotHostNamesTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("BoxInt", "Box_Int32")]
    [InlineData("BoxLong", "Box_Int64")]
    [InlineData("ContextBox", "Box_Int32")]
    [InlineData("PairConstructedFirst", "Pair_Q1_Int32_Int32")]
    [InlineData("PairThreeArguments", "Pair_Q_Int32_Int32")]
    [InlineData("PairNested", "Pair_Q_Pair2_Int32_Int32")]
    [InlineData("InnerInt", "Inner")]
    [InlineData("CellInt", "Cell_Int32")]
    [InlineData("CellLong", "Cell_Int64")]
    [InlineData("LeafInt", "Leaf_Int32")]
    [InlineData("LeafLong", "Leaf_Int64")]
    [InlineData("ArrayArgument", "Box_Array_Int32")]
    [InlineData("Plain", "Q")]
    [InlineData("Keyword", "@struct")]
    public void GetNativeStructName_FieldType_ReadsTheTypeArguments(string field, string expected)
    {
        var type = GetFieldType(field);

        Assert.Equal(expected, AotHostNames.GetNativeStructName(type));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("InnerInt", "AotContexts.P_Int32.Inner")]
    [InlineData("InnerLong", "AotContexts.P_Int64.Inner")]
    [InlineData("CellInt", "AotContexts.Cell_Int32")]
    [InlineData("BoxLong", "AotContexts.Box_Int64")]
    [InlineData("LeafLong", "AotContexts.Leaf_Int64")]
    public void GetAotStructPath_FieldType_NestsInTheShadowOfAConstructedParent(string field, string expected)
    {
        var type = GetFieldType(field);

        Assert.Equal(expected, AotHostNames.GetAotStructPath(type));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("NullableBox", "__gsharp_nullable_of_Box_Int32")]
    [InlineData("TupleBox", "__gsharp_tuple_of_2_Box1_Int32_Int32")]
    public void GetNativeStructName_NullableOrTuple_KeysTheConstructedElement(string field, string expected)
    {
        var type = GetFieldType(field);

        Assert.Equal(expected, AotHostNames.GetNativeStructName(type));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetMarshalMethodName_TwoConstructions_AreDifferent()
    {
        var first = AotHostNames.GetMarshalMethodName(GetFieldType("BoxInt"));
        var second = AotHostNames.GetMarshalMethodName(GetFieldType("BoxLong"));

        Assert.Equal("Marshal_Box_Int32", first);
        Assert.Equal("Marshal_Box_Int64", second);
    }

    // The separator of a nested type is not in the name of a type argument, so these two share a name: GSH0058
    // reports them (AotContextNameTests)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetNativeStructName_NestedArgumentAndSplitArguments_ShareAName()
    {
        var nested = AotHostNames.GetNativeStructName(GetFieldType("NestedArgument"));
        var split = AotHostNames.GetNativeStructName(GetFieldType("SplitArguments"));

        Assert.Equal("Pair_Holder1_Int32_Inner_Q", nested);
        Assert.Equal(nested, split);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetMarshalMethodName_ConstructedFirstArgumentAndThreeArguments_AreDifferent()
    {
        var constructed = AotHostNames.GetMarshalMethodName(GetFieldType("PairConstructedFirst"));
        var three = AotHostNames.GetMarshalMethodName(GetFieldType("PairThreeArguments"));

        Assert.NotEqual(three, constructed);
    }

    private static ITypeSymbol GetFieldType(string field)
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            RoslynTestUtility.ReadTestCase(Path.Combine("Generator", "AotHostNames_Fields.cs")));
        var fields = Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName("Fields"));
        var symbol = Assert.Single(fields.GetMembers(field));
        return Assert.IsAssignableFrom<IFieldSymbol>(symbol).Type;
    }
}
