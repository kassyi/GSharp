#nullable enable
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Building;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the kind that <see cref="IrConversionKinds.Of"/> gives a conversion of an enum: only a conversion between
/// numbers and enums with an enum on one side is an enum conversion; boxing an enum and unboxing one are storage
/// conversions, and a conversion between numbers stays numeric.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrConversionKindsTests
{
    private const string Cases = "Ir/IrInvariantFormCases.cs";
    private const string Permission = "IrInvariantFormCases.Permission";

    [Theory]
    [InlineData(Permission, "System.Enum", "Boxing")]
    [InlineData(Permission, "System.Object", "Boxing")]
    [InlineData("System.Object", Permission, "Unboxing")]
    [InlineData(Permission, "System.Int32", "Enumeration")]
    [InlineData("System.Int32", Permission, "Enumeration")]
    [InlineData(Permission, "System.Char", "Enumeration")]
    [InlineData("System.Decimal", Permission, "Enumeration")]
    [InlineData("System.Int32", "System.Int64", "Numeric")]
    [Scenario(TestScenario.Boundary)]
    public void Of_ConversionOfAnEnum_GivesItsKind(string from, string to, string expected)
    {
        var compilation = IrTestCases.Compile(Cases);
        var fromType = compilation.GetTypeByMetadataName(from) ?? throw new InvalidOperationException(from);
        var toType = compilation.GetTypeByMetadataName(to) ?? throw new InvalidOperationException(to);

        var kind = IrConversionKinds.Of(compilation.ClassifyCommonConversion(fromType, toType), fromType, toType,
            operandIsConstant: false);

        Assert.Equal(expected, kind.ToString());
    }
}
