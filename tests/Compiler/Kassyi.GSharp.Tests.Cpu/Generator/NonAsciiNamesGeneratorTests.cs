using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// The C++ and CUDA source that the generator writes is ASCII, also when the C# names are not: MSVC and nvcc read a
/// source file in the code page of the machine (932 in Japan, 1252 on the CI runners), so a byte above 0x7F in it can
/// become another character, swallow the character after it or end the build (#2579 (A non-ASCII identifier in device
/// code fails the native build on Windows code pages other than UTF-8)). Adding <c>/utf-8</c> does not help nvcc, whose
/// front end reads the text that the host preprocessor writes in the code page of the machine, so the source stays ASCII.
/// </summary>
[Category(TestCategory.Compiler)]
public class NonAsciiNamesGeneratorTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Generator/NonAsciiNames.cu.cs");

    // mutant: the escaped branch of CppNameResolver.AppendCppName removed (the names are written as they are)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Cpu", ".g.cpp")]
    [InlineData("Cuda", ".g.cu")]
    public void GeneratedNativeSource_NonAsciiNames_IsAscii(string dialect, string extension)
    {
        var files = GenerateFiles(dialect);

        var offending = files
            .Select(static file => (file.Key, Index: file.Value.AsSpan().IndexOfAnyExceptInRange('\0', '\u007f')))
            .Where(static f => f.Index >= 0)
            .Select(static f => $"{f.Key}: offset {f.Index}")
            .ToList();

        Assert.Contains(files.Keys, key => key.EndsWith(extension, StringComparison.Ordinal));
        Assert.True(offending.Count == 0, "A character above 0x7F in the generated source:" + Environment.NewLine +
                                          string.Join(Environment.NewLine, offending));
    }

    // The names reach the source through the escaped families (the scan above would also pass for a source without
    // them): locals, parameters and members of the struct, the backing field of the property that uses the field
    // keyword, and the hidden fields of the primary constructor
    // mutant: the escaped member prefix of CppNameResolver.AppendCppName written for the backing field family
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cpu", ".g.cpp")]
    [InlineData("Cuda", ".g.cu")]
    public void GeneratedNativeSource_NonAsciiNames_UsesTheEscapedFamilies(string dialect, string extension)
    {
        var source = GenerateFiles(dialect).First(file => file.Key.EndsWith(extension, StringComparison.Ordinal)).Value;

        string[] expected =
        [
            "__gsharp_idx_", "__gsharp_mbx__x0000e9", "__gsharp_mbx__x005909", "__gsharp_mbx__x00548c",
            "__gsharp_bfx__x005024", "__gsharp_mbx__x005de6", "__gsharp_mbx__x0053f3"
        ];
        foreach (var name in expected)
        {
            Assert.Contains(name, source, StringComparison.Ordinal);
        }
    }

    // The message of the layout static_assert names the C# type and member
    // mutant: StructDefinitionEmitter writing the C# member name of the offset static_assert as it is
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GeneratedNativeSource_LayoutAssertOfNonAsciiMember_NamesItInAscii()
    {
        var source = GenerateFiles("Cpu").First(file => file.Key.EndsWith(".g.cpp", StringComparison.Ordinal)).Value;

        Assert.Contains("\"NonAsciiTest.Punkt._x0000e9: offset\"", source, StringComparison.Ordinal);
    }

    // The generated files of one run, by file name
    private static Dictionary<string, string> GenerateFiles(string dialect)
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var options = new Dictionary<string, string>
            {
                { "build_property.IntermediateOutputPath", "." },
                { "build_property.MSBuildProjectDirectory", directory }
            };
            var (_, _, diagnostics) = GeneratorTestRunner.RunGenerator(s_source, dialect, options);
            Assert.Empty(diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error));

            // The symbol file and the manifest name the C# declarations, in JSON, and are not read by a C++ compiler
            return Directory.EnumerateFiles(directory)
                .Where(static path => !path.EndsWith(".json", StringComparison.Ordinal))
                .ToDictionary(static path => Path.GetFileName(path), static path => File.ReadAllText(path),
                    StringComparer.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
