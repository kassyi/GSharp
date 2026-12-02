#nullable enable
using System.IO;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Cpu.Generator;

/// <summary>
/// The kind of build (release or checked) is not in the text of a body: it is the one line that the CUDA module
/// starts with, <c>#define GSHARP_CHECKED 1</c>, which the prelude reads to keep or drop the range and index checks.
/// This is the premise that lets a route spell a body once for both kinds of build; the test runs the syntax route.
/// </summary>
[Category(TestCategory.Compiler)]
public class CheckedBuildModuleTests
{
    private const string DefineLine = "#define GSHARP_CHECKED 1";
    private const string HashHeader = "// gsharp-symbols: ";
    private const string AssemblyName = "MegaTestCompilationBase";

    // Device code with every form a check is made for: an index, a division, a slice and a call between functions
    private const string Source =
        "using Kassyi.GSharp.Core;\n" +
        "namespace CheckedBuildTest\n" +
        "{\n" +
        "public static partial class Kernels\n" +
        "{\n" +
        "    [GpuDeviceFunction]\n" +
        "    public static int Pick(int[] data, int index, int divisor) { return data[index] / divisor; }\n" +
        "\n" +
        "    [GpuDeviceFunction]\n" +
        "    public static int First(int[] data, bool flag) { int x = 1; if (flag) { return x; } return data[0]; }\n" +
        "\n" +
        "    [GpuKernel]\n" +
        "    public static void Fill(int[] data, int divisor)\n" +
        "    {\n" +
        "        int i = ThreadIndex.X;\n" +
        "        data[i] = Pick(data, i, divisor) + First(data, i > 0);\n" +
        "    }\n" +
        "}\n" +
        "}\n";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaModule_CheckedBuild_DiffersFromReleaseInTheDefineLineOnly()
    {
        var release = GenerateModule(isCheckedBuild: false);
        var checkedModule = GenerateModule(isCheckedBuild: true);

        // The first line is the hash of the sources, then the define of the checked build, then the module as in the
        // release build
        var releaseLines = LinesOf(release);
        var checkedLines = LinesOf(checkedModule);
        Assert.StartsWith(HashHeader, releaseLines[0], StringComparison.Ordinal);
        Assert.StartsWith(HashHeader, checkedLines[0], StringComparison.Ordinal);
        Assert.Equal(DefineLine, checkedLines[1]);
        Assert.DoesNotContain(releaseLines, static line => line == DefineLine);
        Assert.Equal(releaseLines.Skip(1), checkedLines.Skip(2));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaModule_BothBuilds_HoldTheDeviceFunctionsAndTheKernel()
    {
        var release = GenerateModule(isCheckedBuild: false);

        Assert.Contains("__gsharp_fn_CheckedBuildTest__Kernels__Pick", release, StringComparison.Ordinal);
        Assert.Contains("__gsharp_fn_CheckedBuildTest__Kernels__First", release, StringComparison.Ordinal);
        Assert.Contains("__gsharp_k_CheckedBuildTest__Kernels__Fill", release, StringComparison.Ordinal);
    }

    private static List<string> LinesOf(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private static string GenerateModule(bool isCheckedBuild)
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var options = new Dictionary<string, string>
            {
                { "build_property.IntermediateOutputPath", "." },
                { "build_property.MSBuildProjectDirectory", directory },
                { "build_property.GSharpCheckedBuild", isCheckedBuild ? "true" : "false" }
            };
            var (_, _, diagnostics) = GeneratorTestRunner.RunGenerator(RoslynTestUtility.CreateCompilation(Source),
                "Cuda", options);
            var path = Path.Combine(directory, $"Kassyi.GSharp.Kernels_{AssemblyName}.g.cu");
            Assert.True(File.Exists(path),
                "The generator wrote " + string.Join(", ", Directory.GetFiles(directory)) + "; diagnostics: " +
                string.Join("; ", diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));
            return File.ReadAllText(path);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
