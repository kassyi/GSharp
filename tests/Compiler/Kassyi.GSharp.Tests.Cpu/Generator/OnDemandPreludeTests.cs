using Kassyi.GSharp.Compiler.Aot;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// A header of <see cref="NativeModuleAssembler.OnDemandHeaders"/> is added to the prelude of a module only when the
/// device code of the module names the type it defines, so a module that does not use the type sends nvcc or cl
/// not one byte more.
/// </summary>
[Category(TestCategory.Compiler)]
public class OnDemandPreludeTests
{
    private const string Mark = "__gsharp_string";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AppendOnDemandHeaders_DeviceCodeNamesTheType_AddsTheHeader()
    {
        var prelude = NativeModuleAssembler.AppendOnDemandHeaders("PRELUDE", "int f(" + Mark + " text) { return 0; }");

        Assert.StartsWith("PRELUDE\n", prelude, StringComparison.Ordinal);
        Assert.EndsWith(GSharpPreludeResources.StringView, prelude, StringComparison.Ordinal);
        Assert.Contains("struct " + Mark + " {", prelude, StringComparison.Ordinal);
    }

    // A tuple is spelled from its type (System_ValueTuple<int, long long>), so the type name is the mark of its header
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AppendOnDemandHeaders_DeviceCodeNamesValueTuple_AddsOnlyItsHeader()
    {
        var prelude = NativeModuleAssembler.AppendOnDemandHeaders("PRELUDE",
            "int f(System_ValueTuple<int, long long> t) { return t.Item1; }");

        Assert.Equal("PRELUDE\n" + GSharpPreludeResources.ValueTuple, prelude);
        Assert.Contains("struct System_ValueTuple<T1, T2> {", prelude, StringComparison.Ordinal);
        Assert.Equal("PRELUDE",
            NativeModuleAssembler.AppendOnDemandHeaders("PRELUDE", "int f(System_ValueTupleLike t) { return 0; }"));
    }

    [Theory]
    [InlineData("int f(int x) { return x; }")]
    [InlineData("char16_t c = __gsharp_string_char(u\"ab\", 1);")]
    [InlineData("int __gsharp_string_x = 0; int y__gsharp_string = 1;")]
    [InlineData("")]
    [Scenario(TestScenario.Boundary)]
    public void AppendOnDemandHeaders_DeviceCodeDoesNotNameTheType_LeavesThePreludeAsItIs(string deviceSource)
    {
        Assert.Equal("PRELUDE", NativeModuleAssembler.AppendOnDemandHeaders("PRELUDE", deviceSource));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Scenario(TestScenario.Boundary)]
    public void GetPreludeSource_ModuleWithoutTheType_IsTheBasePreludeOfTheDialect(bool isCuda)
    {
        var dialect = TranspilerDialects.Create(isCuda ? "Cuda" : "Cpu");

        Assert.Equal(
            NativeModuleAssembler.GetPreludeSource(dialect),
            NativeModuleAssembler.GetPreludeSource(dialect, "int f(int x) { return x; }"));
        Assert.NotEqual(
            NativeModuleAssembler.GetPreludeSource(dialect),
            NativeModuleAssembler.GetPreludeSource(dialect, Mark + " s;"));
    }
}
