using Kassyi.GSharp.Naming;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// A user name with a character outside ASCII is written to the C++ source in the escaped family of its kind, so that
/// the source is ASCII whatever the code page of the C++ compiler is (#2579 (A non-ASCII identifier in device code fails
/// the native build on Windows code pages other than UTF-8)), and a name of ASCII characters is written as it was.
/// </summary>
[Category(TestCategory.Unit)]
public class CppNameEscapingTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AppendCppName_NonAsciiLocal_EscapesWithTheExtendedFamily()
    {
        Assert.Equal("__gsharp_idx_3__x0000e9", CppName.FunctionScope(3, "é").ToString());
    }

    // mutant: CppNameResolver.AppendCppName without the escaped branch (the name is written as it is)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("é", "__gsharp_ilx_2_3__x0000e9")]
    [InlineData("変数", "__gsharp_ilx_2_3__x005909_x006570")]
    [InlineData("a_é", "__gsharp_ilx_2_3_a_u_x0000e9")]
    public void AppendCppName_NonAsciiInlinedLocal_KeepsTheRegionAndTheOrdinal(string name, string expected)
    {
        Assert.Equal(expected, CppName.FunctionScope(3, name, region: 2).ToString());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AppendCppName_NonAsciiLocalWithoutOrdinal_OmitsTheOrdinal()
    {
        Assert.Equal("__gsharp_idx__x005909", CppName.FunctionScope(-1, "変").ToString());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AppendCppName_NonAsciiMemberAndBackingField_EscapeWithTheirFamilies()
    {
        Assert.Equal("__gsharp_mbx__x005909", CppName.Member("変").ToString());
        Assert.Equal("__gsharp_bfx__x0000e9", CppName.BackingField("é").ToString());
    }

    // The names of the families without x are unchanged: no snapshot and no symbol file line of an ASCII name moves
    // mutant: the escaped condition of AppendCppName always true
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("value", "__gsharp_id_3_value")]
    [InlineData("_x0000e9", "__gsharp_id_3__x0000e9")]
    [InlineData("a_b", "__gsharp_id_3_a_b")]
    public void AppendCppName_AsciiLocal_IsUnchanged(string name, string expected)
    {
        Assert.Equal(expected, CppName.FunctionScope(3, name).ToString());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AppendCppName_AsciiMemberAndBackingField_AreUnchanged()
    {
        Assert.Equal("__gsharp_mb_Length", CppName.Member("Length").ToString());
        Assert.Equal("__gsharp_bf_Scale", CppName.BackingField("Scale").ToString());
    }

    // Verbatim names (an external declaration) and global names (already encoded) are not renamed by this family
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void AppendCppName_VerbatimAndGlobalNames_AreWrittenAsTheyAre()
    {
        Assert.Equal("é", CppName.Verbatim("é").ToString());
        Assert.Equal("__gsharp_fn_K", CppName.Global("__gsharp_fn_K").ToString());
    }

    // An ASCII name that spells an escape and the name that it escapes give two C++ names: with one prefix for both,
    // member _x0000e9 and member é would be the same data member
    // mutant: the escaped family of a member written with MemberPrefix
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void AppendCppName_AsciiEscapeLookalikeAndNonAscii_DoNotCollide()
    {
        Assert.NotEqual(CppName.Member("_x0000e9").ToString(), CppName.Member("é").ToString());
        Assert.NotEqual(CppName.FunctionScope(3, "_x0000e9").ToString(), CppName.FunctionScope(3, "é").ToString());
        Assert.NotEqual(CppName.BackingField("_x0000e9").ToString(), CppName.BackingField("é").ToString());
    }

    // The name a family writes is read back as the C# name: the symbol files and the demangle mode print it
    // mutant: TryDecodeEscapedFamily taking the body as it is (TrySetName)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("é")]
    [InlineData("変数")]
    [InlineData("a_é")]
    [InlineData("_é")]
    [InlineData("x\U0001D6D1")]
    [InlineData("é1")]
    public void TryDecode_ExtendedFamilies_ReadBackTheCSharpName(string name)
    {
        var withoutRegion = CppName.FunctionScope(3, name).ToString();
        var withRegion = CppName.FunctionScope(3, name, region: 12).ToString();
        var withoutOrdinal = CppName.FunctionScope(-1, name).ToString();

        foreach (var cppName in new[]
                 {
                     withoutRegion, withRegion, withoutOrdinal, CppName.Member(name).ToString()
                 })
        {
            Assert.True(GSharpNameEncoding.TryDecode(cppName, out var decoded), cppName);
            Assert.Equal(name, decoded);
        }

        Assert.True(GSharpNameEncoding.TryDecode(CppName.BackingField(name).ToString(), out var field));
        Assert.Equal(name + ".field", field);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("__gsharp_idx_")]
    [InlineData("__gsharp_idx_3_")]
    [InlineData("__gsharp_ilx_2_")]
    [InlineData("__gsharp_ilx__x0000e9")]
    [InlineData("__gsharp_mbx_")]
    [InlineData("__gsharp_bfx_")]
    [InlineData("__gsharp_mbx__x0000")]
    [InlineData("__gsharp_mbx__xzzzzzz")]
    public void TryDecode_ExtendedFamilyWithoutAWholeName_ReturnsFalse(string identifier)
    {
        Assert.False(GSharpNameEncoding.TryDecode(identifier, out var name));
        Assert.Equal(string.Empty, name);
    }

    // What the build log reader prints for a compiler message about a renamed name
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DescribeRenamedIdentifiers_ExtendedFamilies_PrintsTheCppNameAndTheCSharpName()
    {
        const string Message = "error C2065: '__gsharp_idx_3__x0000e9': undeclared; see __gsharp_mbx__x005909";

        Assert.Equal("__gsharp_idx_3__x0000e9 = é, __gsharp_mbx__x005909 = 変",
            GSharpNameEncoding.DescribeRenamedIdentifiers(Message));
        Assert.Equal("error C2065: 'é': undeclared; see 変", GSharpNameEncoding.DecodeText(Message));
    }

    // The symbol file names the kind of each renamed name; a family that the kind test does not know would fall to "id"
    // mutant: the EscapedMemberPrefix test removed from the kind of BuildSymbolFileContent
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void BuildSymbolFileContent_ExtendedFamilies_NamesTheKind()
    {
        const string Source = "int __gsharp_idx_3__x0000e9 = 0; s.__gsharp_mbx__x005909 = 1; s.__gsharp_bfx__x0000e9 = 2;";

        var content = GSharpNameEncoding.BuildSymbolFileContent(Source, "Cpu");

        Assert.Contains("\"cpp\":\"__gsharp_idx_3__x0000e9\",\"kind\":\"id\",\"cs\":\"é\"", content, StringComparison.Ordinal);
        Assert.Contains("\"cpp\":\"__gsharp_mbx__x005909\",\"kind\":\"member\",\"cs\":\"変\"", content,
            StringComparison.Ordinal);
        Assert.Contains("\"cpp\":\"__gsharp_bfx__x0000e9\",\"kind\":\"member\",\"cs\":\"é.field\"", content,
            StringComparison.Ordinal);
    }
}
