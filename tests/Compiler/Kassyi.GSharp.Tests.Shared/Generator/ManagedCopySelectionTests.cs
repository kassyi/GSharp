#nullable enable
using System.Text.RegularExpressions;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Generator;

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
            using Kassyi.GSharp.Core;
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

        Assert.Matches(@"__gsharp_managed_\w*Reads\(", text);
        Assert.DoesNotMatch(@"__gsharp_managed_\w*Plain\b", text);
        Assert.Contains("Probe.Fns.Plain(t)", text, StringComparison.Ordinal);
    }

    // An extern alias is written as it stands, and the generated file has no extern alias directive (#2621)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ExternAlias_ManagedOutput_FailsWithCs0432AndNoGshDiagnostic()
    {
        var library = CSharpCompilation.Create(
            "AliasedLib",
            [CSharpSyntaxTree.ParseText("namespace N { public struct T { public int V; } }")],
            RoslynTestUtility.BaseReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        const string source = """
            extern alias X;
            using Kassyi.GSharp.Core;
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
            .AddReferences(library.ToMetadataReference().WithAliases(["X"]));

        GenerateText(compilation, out var generatorDiagnostics, out var output);

        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(generatorDiagnostics.Where(static d => d.Id.StartsWith("GSH", StringComparison.Ordinal)));
        Assert.Contains(output.GetDiagnostics(), static d => d.Id == "CS0432");
    }
}
