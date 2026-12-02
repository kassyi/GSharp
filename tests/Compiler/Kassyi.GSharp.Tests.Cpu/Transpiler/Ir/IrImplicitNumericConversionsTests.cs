#nullable enable
using Kassyi.GSharp.Compiler.Ir.Classifying;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// <see cref="IrImplicitNumericConversions.Exists"/> against the table of implicit numeric conversions of the C# spec
/// (§10.2.3), written here row by row as the oracle.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrImplicitNumericConversionsTests
{
    private const string SByte = "sbyte";
    private const string Byte = "byte";
    private const string Short = "short";
    private const string UShort = "ushort";
    private const string Char = "char";
    private const string Int = "int";
    private const string UInt = "uint";
    private const string Long = "long";
    private const string ULong = "ulong";
    private const string NInt = "nint";
    private const string NUInt = "nuint";
    private const string Float = "float";
    private const string Double = "double";
    private const string Decimal = "decimal";
    private const string Text = "string";
    private const string Null = "null";

    /// <summary>The table of the spec: a source type and every type it converts to implicitly.</summary>
    private static readonly Dictionary<string, string[]> SpecTable = new()
    {
        [SByte] = [Short, Int, Long, Float, Double, Decimal, NInt],
        [Byte] = [Short, UShort, Int, UInt, Long, ULong, Float, Double, Decimal, NInt, NUInt],
        [Short] = [Int, Long, Float, Double, Decimal, NInt],
        [UShort] = [Int, UInt, Long, ULong, Float, Double, Decimal, NInt, NUInt],
        [Int] = [Long, Float, Double, Decimal, NInt],
        [UInt] = [Long, ULong, Float, Double, Decimal, NUInt],
        [Long] = [Float, Double, Decimal],
        [ULong] = [Float, Double, Decimal],
        [NInt] = [Long, Float, Double, Decimal],
        [NUInt] = [ULong, Float, Double, Decimal],
        [Char] = [UShort, Int, UInt, Long, ULong, Float, Double, Decimal, NInt, NUInt],
        [Float] = [Double],
        [Double] = [],
        [Decimal] = []
    };

    private static readonly string[] Names =
        [SByte, Byte, Short, UShort, Char, Int, UInt, Long, ULong, NInt, NUInt, Float, Double, Decimal, Text, Null];

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Exists_EveryPairOfTypes_MatchesTheTableOfTheSpec()
    {
        var compilation = IrTestCases.Compile(IrTestCases.BuilderCases);
        var mismatches = new List<string>();
        foreach (var from in Names)
        {
            foreach (var to in Names)
            {
                var expected = SpecTable.TryGetValue(from, out var targets) && targets.Contains(to);
                var actual = IrImplicitNumericConversions.Exists(Symbol(compilation, from), Symbol(compilation, to));
                if (expected != actual)
                {
                    mismatches.Add($"{from} -> {to}: spec {expected}, Exists {actual}");
                }
            }
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Exists_TheSpecTable_CountsEveryRowOnce()
    {
        Assert.Equal(14, SpecTable.Count);
        Assert.Equal(69, SpecTable.Values.Sum(static targets => targets.Length));
    }

    private static ITypeSymbol? Symbol(Compilation compilation, string name) => name switch
    {
        SByte => compilation.GetSpecialType(SpecialType.System_SByte),
        Byte => compilation.GetSpecialType(SpecialType.System_Byte),
        Short => compilation.GetSpecialType(SpecialType.System_Int16),
        UShort => compilation.GetSpecialType(SpecialType.System_UInt16),
        Char => compilation.GetSpecialType(SpecialType.System_Char),
        Int => compilation.GetSpecialType(SpecialType.System_Int32),
        UInt => compilation.GetSpecialType(SpecialType.System_UInt32),
        Long => compilation.GetSpecialType(SpecialType.System_Int64),
        ULong => compilation.GetSpecialType(SpecialType.System_UInt64),
        NInt => compilation.CreateNativeIntegerTypeSymbol(signed: true),
        NUInt => compilation.CreateNativeIntegerTypeSymbol(signed: false),
        Float => compilation.GetSpecialType(SpecialType.System_Single),
        Double => compilation.GetSpecialType(SpecialType.System_Double),
        Decimal => compilation.GetSpecialType(SpecialType.System_Decimal),
        Text => compilation.GetSpecialType(SpecialType.System_String),
        _ => null
    };
}
