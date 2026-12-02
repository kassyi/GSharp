using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// The string view header is part of a native module when the device code of the module, kernels included, names the
/// type: a kernel that uses a string value without calling a function that takes one still needs it, in the AOT module
/// and in the shared prelude of the JIT path. A module without strings does not get it.
/// </summary>
[Category(TestCategory.Compiler)]
public class OnDemandPreludeModuleTests
{
    private const string Definition = "struct __gsharp_string {";

    private static readonly string s_kernelOnly = RoslynTestUtility.ReadTestCase("Generator/KernelOnlyStrings.cu.cs");

    private static readonly string s_callerInfoBcl = RoslynTestUtility.ReadTestCase("Generator/CallerInfoBclCalls.cu.cs");

    private static readonly string s_noStrings = RoslynTestUtility.ReadTestCase("Generator/NativeModuleAssembly.cu.cs");

    [Theory]
    [InlineData("Cpu", ".g.cpp")]
    [InlineData("Cuda", ".g.cu")]
    [Scenario(TestScenario.HappyPath)]
    public void AotModule_KernelUsesAStringValueOnly_HasTheStringViewHeader(string dialect, string extension)
    {
        var module = WriteAotSource(s_kernelOnly, dialect, extension);

        Assert.Contains(Definition, module, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.HappyPath)]
    public void SharedPrelude_KernelUsesAStringValueOnly_HasTheStringViewHeader(string dialect)
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_kernelOnly, dialect);
        var prelude = output.SyntaxTrees
            .Single(t => t.FilePath.EndsWith($"GSharpShared{dialect}Prelude.g.cs", StringComparison.Ordinal))
            .ToString();

        Assert.Contains(Definition, prelude, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cpu", ".g.cpp")]
    [InlineData("Cuda", ".g.cu")]
    [Scenario(TestScenario.Boundary)]
    public void AotModule_NoStringInTheDeviceCode_HasNoStringViewHeader(string dialect, string extension)
    {
        var module = WriteAotSource(s_noStrings, dialect, extension);

        Assert.DoesNotContain(Definition, module, StringComparison.Ordinal);
    }

    // new SharedMemory<T>(n) and ArgumentNullException.ThrowIfNull omit caller-info string parameters: they are not a
    // device function of the user, so no string is written for them
    [Theory]
    [InlineData("Cpu", ".g.cpp")]
    [InlineData("Cuda", ".g.cu")]
    [Scenario(TestScenario.Boundary)]
    public void AotModule_CallerInfoOfMappedCalls_WritesNoString(string dialect, string extension)
    {
        var module = WriteAotSource(s_callerInfoBcl, dialect, extension);

        Assert.DoesNotContain("__gsharp_string_of", module, StringComparison.Ordinal);
        Assert.DoesNotContain(Definition, module, StringComparison.Ordinal);
    }

    private static string WriteAotSource(string source, string dialect, string extension)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var options = new Dictionary<string, string>
            {
                { "build_property.IntermediateOutputPath", "." },
                { "build_property.MSBuildProjectDirectory", tempDir }
            };
            GeneratorTestRunner.RunGenerator(source, dialect, options);
            return File.ReadAllText(Path.Combine(tempDir, $"Kassyi.GSharp.Kernels_MegaTestCompilationBase{extension}"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
