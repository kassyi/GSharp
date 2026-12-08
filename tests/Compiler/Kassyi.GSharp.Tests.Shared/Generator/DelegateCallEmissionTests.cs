using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// A call of a delegate on the device costs nothing for a delegate that is not null: it is the call itself, with no compare
/// and no branch in front of it. Only the null delegate (the tag type of the prelude) turns the call into the trap.
/// </summary>
[Category(TestCategory.Compiler)]
public class DelegateCallEmissionTests
{
    private static readonly Lazy<string> s_cudaModule = new(static () =>
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var options = new Dictionary<string, string>
            {
                { "build_property.IntermediateOutputPath", "." },
                { "build_property.MSBuildProjectDirectory", directory },
            };
            var (_, output, diagnostics) = GeneratorTestRunner.RunGenerator(
                RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase("Generator/DelegateCallEmission.cu.cs")),
                "Cuda",
                options);
            var modules = Directory.GetFiles(directory, "*.g.cu");
            if (modules.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Expected one CUDA module, found {modules.Length}: {string.Join(", ", modules)}; diagnostics: " +
                    string.Join("; ", diagnostics.Select(static d => d.ToString())) + "; trees: " +
                    string.Join(", ", output.SyntaxTrees.Select(static t => t.FilePath)) + "; errors: " +
                    string.Join("; ", output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error).Select(static d => d.ToString())));
            }

            return File.ReadAllText(modules[0]);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    });

    // The code of the test case: what follows its first function (the prelude before it defines the helpers, which hold
    // the words that the assertions look for)
    private static ReadOnlySpan<char> UserCode()
    {
        var module = s_cudaModule.Value.AsSpan();
        var start = module.IndexOf("__gsharp_fn_DelegateCallEmissionTest", StringComparison.Ordinal);
        Assert.True(start >= 0, "the function of the test case is in the module");
        return module[start..];
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaModule_CallOfADelegateParameter_IsTheHolderCallWithNoCompareInFront()
    {
        var code = UserCode();

        Assert.True(code.Contains("return __gsharp_delegate_call(__gsharp_id_0_f)(", StringComparison.Ordinal));
        Assert.False(code.Contains("__gsharp_delegate_is_null(", StringComparison.Ordinal));
        Assert.False(code.Contains("==nullptr", StringComparison.Ordinal));
        Assert.False(code.Contains("!=nullptr", StringComparison.Ordinal));
    }

    // A local that holds a lambda or a method is called as it is: the closure and the function pointer are never null
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaModule_CallOfAClosureOrAMethodGroupLocal_HasNoNullTestAtTheCall()
    {
        var code = UserCode();

        Assert.True(code.Contains("__gsharp_delegate_call(", StringComparison.Ordinal));
        Assert.False(code.Contains("__gsharp_delegate_is_null", StringComparison.Ordinal));
        Assert.False(code.Contains("nullptr", StringComparison.Ordinal));
    }
}
