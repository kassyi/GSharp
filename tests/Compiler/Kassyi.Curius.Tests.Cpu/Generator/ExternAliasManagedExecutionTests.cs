#nullable enable
using System.Reflection;
using System.Runtime.Loader;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Generator;

/// <summary>
/// A kernel with a barrier and a local of an extern alias type, built in memory with the generated managed state machine
/// and run on the managed fallback.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
[Collection(TestCollections.GlobalStateSequential)]
public class ExternAliasManagedExecutionTests
{
    private const string Source = """
        extern alias X;
        using Kassyi.Curius.Core;
        namespace AliasRun;
        public static partial class AliasRunKernels
        {
            [GpuKernel]
            public static void AliasRunKernel(int[] o)
            {
                int t = ThreadIndex.X;
                Gpu.SyncThreads();
                X::N.T v = new X::N.T { V = 5 };
                o[t] = v.V + t;
            }
        }

        public static class Runner
        {
            public static void Go(int[] o) => AliasRunKernels.LaunchAliasRunKernel(o, blockDimX: 4);
        }
        """;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AliasRunKernel_ManagedExecution_WritesFivePlusTheThreadIndex()
    {
        var library = CSharpCompilation.Create("AliasedLib",
            [CSharpSyntaxTree.ParseText("namespace N { public struct T { public int V; } }")],
            RoslynTestUtility.BaseReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var libraryImage = new MemoryStream();
        Assert.True(library.Emit(libraryImage).Success);
        var libraryBytes = libraryImage.ToArray();
        var compilation = RoslynTestUtility.CreateCompilation(Source)
            .AddReferences(MetadataReference.CreateFromImage(libraryBytes).WithAliases(["X"]));
        var (_, output, _) = GeneratorTestRunner.RunGenerator(compilation, "Cpu");
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));

        var context = new AssemblyLoadContext("AliasRun", isCollectible: true);
        context.Resolving += (_, name) =>
            name.Name == "AliasedLib" ? context.LoadFromStream(new MemoryStream(libraryBytes)) : null;
        try
        {
            image.Position = 0;
            var assembly = context.LoadFromStream(image);
            var output0 = new int[4];
            ManagedKernelRun.Run(() => InvokeLaunch(assembly, output0));

            Assert.Equal([5, 6, 7, 8], output0);
        }
        finally
        {
            context.Unload();
        }
    }

    // Reflection is the only way to call an assembly that the test compiled at run time
    private static void InvokeLaunch(Assembly assembly, int[] o)
    {
#pragma warning disable RS0030 // The runner lives in an assembly compiled by this test
        var go = assembly.GetType("AliasRun.Runner")?.GetMethod("Go");
        Assert.NotNull(go);
        go.Invoke(null, [o]);
#pragma warning restore RS0030
    }
}
