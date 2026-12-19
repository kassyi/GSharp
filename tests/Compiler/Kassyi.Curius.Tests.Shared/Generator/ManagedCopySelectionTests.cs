#nullable enable
using System.Text.RegularExpressions;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// Which device functions the managed output writes again as C# text (a managed version), and what it does with a form it
/// cannot name. The selection is <c>ManagedVersionAnalysis.HasManagedVersion</c> (a function that does not suspend gets a
/// copy when it holds a managed-only rewrite or reports an access to memory to the race entries).
/// </summary>
[Category(TestCategory.Compiler)]
public class ManagedCopySelectionTests
{
    private static string GenerateText(Compilation compilation, out ImmutableArray<Diagnostic> generatorDiagnostics,
        out Compilation output)
    {
        var (_, outCompilation, diagnostics) = GeneratorTestRunner.RunGenerator(compilation, "Cpu");
        generatorDiagnostics = diagnostics;
        output = outCompilation;
        return string.Join("\n", outCompilation.SyntaxTrees.Select(static tree => tree.ToString()));
    }

    // A function that touches no memory and holds no barrier runs as the user's method; one that reads an array has a copy
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedVersion_FunctionWithoutMemoryAccess_IsCalledAsTheUsersMethod()
    {
        const string source = """
            using Kassyi.Curius.Core;
            namespace Probe;
            public static partial class Fns
            {
                [GpuDeviceFunction]
                public static int Plain(int t) { int q = t; return - -q; }

                [GpuDeviceFunction]
                public static int Reads(int t, int[] a) { int q = a[t]; return - -q; }

                [GpuKernel]
                public static void K(int[] o, int[] a) { int t = ThreadIndex.X; o[t] = Plain(t) + Reads(t, a); }
            }
            """;

        var text = GenerateText(RoslynTestUtility.CreateCompilation(source), out _, out _);

        Assert.Matches(@"__curius_managed_\w*Reads\(", text);
        Assert.DoesNotMatch(@"__curius_managed_\w*Plain\b", text);
        Assert.Contains("Probe.Fns.Plain(t)", text, StringComparison.Ordinal);
    }

    private static CSharpCompilation CreateAliasedLibrary() => CSharpCompilation.Create(
        "AliasedLib",
        [CSharpSyntaxTree.ParseText("namespace N { public struct T { public int V; } }")],
        RoslynTestUtility.BaseReferences,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    // An extern alias is written as it stands, so the generated file repeats the directive (#2621)
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ExternAlias_ManagedOutput_CompilesWithTheDirective()
    {
        const string source = """
            extern alias X;
            using Kassyi.Curius.Core;
            namespace Probe;
            public static partial class AliasKernels
            {
                [GpuKernel]
                public static void AliasKernel(int[] o)
                {
                    int t = ThreadIndex.X;
                    Gpu.SyncThreads();
                    X::N.T v = new X::N.T { V = 5 };
                    o[t] = v.V + t;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source)
            .AddReferences(CreateAliasedLibrary().ToMetadataReference().WithAliases(["X"]));

        var text = GenerateText(compilation, out var generatorDiagnostics, out var output);

        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(generatorDiagnostics.Where(static d => d.Id.StartsWith("CURI", StringComparison.Ordinal)));
        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("extern alias X;", text, StringComparison.Ordinal);
    }

    // Each form that copies the user's code into a generated managed file: the kernel body, a device function with a
    // barrier (its own file, also on CUDA), a directive inside the namespace, a local that lives across a barrier
    [Theory]
    [InlineData("Cpu", "KernelBody")]
    [InlineData("Cuda", "KernelBody")]
    [InlineData("Cpu", "DeviceFunction")]
    [InlineData("Cuda", "DeviceFunction")]
    [InlineData("Cpu", "InsideNamespace")]
    [InlineData("Cuda", "InsideNamespace")]
    [InlineData("Cpu", "LocalAcrossBarrier")]
    [InlineData("Cuda", "LocalAcrossBarrier")]
    [Scenario(TestScenario.Boundary)]
    public void ExternAlias_FormsThatCopyTheUsersCode_CompileOnBothDialects(string dialect, string form)
    {
        var source = form switch
        {
            "KernelBody" => """
                extern alias X;
                using Kassyi.Curius.Core;
                namespace Probe;
                public static partial class AliasKernels
                {
                    [GpuKernel]
                    public static void AliasKernel(int[] o)
                    {
                        int t = ThreadIndex.X;
                        Gpu.SyncThreads();
                        X::N.T v = new X::N.T { V = 5 };
                        o[t] = v.V + t;
                    }
                }
                """,
            "DeviceFunction" => """
                extern alias X;
                using Kassyi.Curius.Core;
                namespace Probe;
                public static partial class AliasKernels
                {
                    [GpuDeviceFunction]
                    public static int Dev(int t)
                    {
                        Gpu.SyncThreads();
                        X::N.T v = new X::N.T { V = 3 };
                        return v.V + t;
                    }

                    [GpuKernel]
                    public static void CallsDev(int[] o) { o[0] = Dev(ThreadIndex.X); }
                }
                """,
            "InsideNamespace" => """
                namespace Probe
                {
                    extern alias X;
                    using Kassyi.Curius.Core;
                    public static partial class InNamespace
                    {
                        [GpuKernel]
                        public static void K(int[] o)
                        {
                            int t = ThreadIndex.X;
                            Gpu.SyncThreads();
                            X::N.T v = new X::N.T { V = 5 };
                            o[t] = v.V + t;
                        }
                    }
                }
                """,
            "LocalAcrossBarrier" => """
                extern alias X;
                using Kassyi.Curius.Core;
                namespace Probe;
                public static partial class AliasKernels
                {
                    [GpuKernel]
                    public static void AliasHoisted(int[] o)
                    {
                        int t = ThreadIndex.X;
                        X::N.T v = new X::N.T { V = 5 };
                        Gpu.SyncThreads();
                        o[t] = v.V + t;
                    }
                }
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null)
        };
        var compilation = RoslynTestUtility.CreateCompilation(source)
            .AddReferences(CreateAliasedLibrary().ToMetadataReference().WithAliases(["X"]));

        var (_, output, generatorDiagnostics) = GeneratorTestRunner.RunGenerator(compilation, dialect);

        Assert.Empty(generatorDiagnostics.Where(static d => d.Id.StartsWith("CURI", StringComparison.Ordinal)));
        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    // A class whose files have no extern alias gets no directive, whatever the compilation references
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ExternAlias_ClassWithoutDirective_GetsNoDirectiveInItsGeneratedFiles()
    {
        const string source = """
            using Kassyi.Curius.Core;
            namespace Probe;
            public static partial class Plain
            {
                [GpuKernel]
                public static void K(int[] o) { int t = ThreadIndex.X; Gpu.SyncThreads(); o[t] = t; }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source)
            .AddReferences(CreateAliasedLibrary().ToMetadataReference().WithAliases(["X"]));

        var text = GenerateText(compilation, out _, out var output);

        Assert.DoesNotContain("extern alias", text, StringComparison.Ordinal);
        Assert.Empty(output.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }
}
