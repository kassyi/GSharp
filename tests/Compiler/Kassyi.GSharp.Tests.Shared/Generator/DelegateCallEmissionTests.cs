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

    // The code of a kernel of the test case: from its definition to the next kernel (ApplyParameter is defined before the
    // kernels, so a delegate_call that the assertions find here is a call of the kernel itself)
    private static string KernelCode(string kernel)
    {
        var module = s_cudaModule.Value;
        var marker = "__global__ void __gsharp_k_DelegateCallEmissionTest__Kernels__" + kernel;
        var start = module.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "the kernel of the test case is in the module");
        var next = module.IndexOf("__global__ void", start + marker.Length, StringComparison.Ordinal);
        return next < 0 ? module[start..] : module[start..next];
    }

    // A local that holds a lambda or a method is called as it is: the closure and the function pointer are never null
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaModule_CallOfAClosureOrAMethodGroupLocal_HasNoNullTestAtTheCall()
    {
        var code = KernelCode("CallsKernel");

        Assert.Matches(@"__gsharp_id_\d+_closure\(", code);
        Assert.Matches(@"__gsharp_id_\d+_group\(", code);
        Assert.DoesNotContain("__gsharp_delegate_call(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_delegate_is_null", code, StringComparison.Ordinal);
        Assert.DoesNotContain("nullptr", code, StringComparison.Ordinal);
    }

    // The closure is the delegate on the device and takes what it is called with: a lambda without parameter types takes the
    // types of the delegate (x / 2 of a Func<float, float> divides floats, whatever the argument at the call is)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaModule_LambdaWithoutParameterTypes_TakesTheParameterTypesOfItsDelegate()
    {
        var code = KernelCode("ParameterTypeKernel");

        Assert.Matches(@"\[&\]\(float __gsharp_id_\d+_x\)", code);
        Assert.DoesNotContain("(auto", code, StringComparison.Ordinal);
    }

    // An in argument written as an assignment is copied before it is passed by address: the closure has no type to name, so
    // the copy is the helper that deduces it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaModule_InArgumentWrittenAsAnAssignment_IsCopiedByTheHelper()
    {
        var code = KernelCode("InArgumentKernel");

        Assert.Matches(@"__gsharp_delegate_copy\([^;]*__gsharp_id_\d+_f=", code);
    }
}
