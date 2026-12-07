#nullable enable
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Kassyi.GSharp.Compiler.Layout;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using static Kassyi.GSharp.Tests.Shared.Layout.TypeLayoutTestHelper;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// The transfer plan of a struct is a tree that shares nothing, so a chain of structs that each hold the struct below
/// twice has a plan whose size doubles with every level: planning it has to share the plan of a struct that was
/// planned already, or the time grows with 2^depth.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class TransferPlanGrowthTests
{
    private const int PlainDepth = 28;
    private const int NullableDepth = 40;

    // Q_n holds Q_(n-1) twice; the leaf is a byte, so that the size 2^n stays within an int
    private static string PlainChain() => Chain("Q", PlainDepth, "public byte X;", static (name, below) =>
        $"public struct {name} {{ public {below} A; public {below} B; }}");

    // U_n holds two U_(n-1)? at offset 0 of an explicit layout, so that the size stays small at any depth
    private static string NullableChain() => Chain("U", NullableDepth, "public int X;", static (name, below) =>
        $"[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] " +
        $"public struct {name} {{ [System.Runtime.InteropServices.FieldOffset(0)] public {below}? A; " +
        $"[System.Runtime.InteropServices.FieldOffset(0)] public {below}? B; }}");

    private static string Chain(string prefix, int depth, string leaf, System.Func<string, string, string> level)
    {
        var source = new StringBuilder();
        source.AppendLine($"public struct {prefix}0 {{ {leaf} }}");
        for (var i = 1; i <= depth; i++)
        {
            source.AppendLine(level($"{prefix}{i}", $"{prefix}{i - 1}"));
        }

        return source.ToString();
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_PlainChainOfTwoFields_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(PlainChain());
        var head = GetType(compilation, $"Q{PlainDepth}");

        var plan = await Task.Run(() => TransferPlanner.Plan(head, s_cudaDialect));

        Assert.IsType<TransferPlan.Blit>(plan);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_ArrayOfAPlainChain_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(PlainChain());
        var array = compilation.CreateArrayTypeSymbol(GetType(compilation, $"Q{PlainDepth}"));

        var plan = await Task.Run(() => TransferPlanner.Plan(array, s_cudaDialect));

        Assert.IsType<TransferPlan.ArrayView>(plan);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_NullableUnionChain_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(NullableChain());
        var head = GetType(compilation, $"U{NullableDepth}");

        var plan = await Task.Run(() => TransferPlanner.Plan(head, s_cudaDialect));

        // Every nullable is 8 bytes on both sides, so the whole chain is one block
        Assert.IsType<TransferPlan.Blit>(plan);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task TryFindArrayField_ChainWithoutArrays_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(PlainChain());
        var head = GetType(compilation, $"Q{PlainDepth}");

        var found = await Task.Run(() => TransferClassifier.TryFindArrayField(head, out _));

        Assert.False(found);
    }

    [Fact(Timeout = 60_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task RunGenerator_KernelParameterOfAPlainChain_Completes()
    {
        var source = $$"""
            using Kassyi.GSharp.Core;

            {{PlainChain()}}

            public static partial class PlanGrowthKernels
            {
                [GpuKernel]
                public static void PlainChainKernel(Q{{PlainDepth}}[] data) { }
            }
            """;

        var (driver, _, diagnostics) = await Task.Run(() => GeneratorTestRunner.RunGenerator(source));

        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        AssertLauncherGenerated(run, "LaunchPlainChainKernel");
    }

    [Fact(Timeout = 60_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task RunGenerator_KernelParameterOfANullableChain_Completes()
    {
        var source = $$"""
            using Kassyi.GSharp.Core;

            {{NullableChain()}}

            public static partial class PlanGrowthKernels
            {
                [GpuKernel]
                public static void NullableChainKernel(U{{NullableDepth}}[] data) { }
            }
            """;

        var (driver, _, diagnostics) = await Task.Run(() => GeneratorTestRunner.RunGenerator(source));

        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        AssertLauncherGenerated(run, "LaunchNullableChainKernel");
    }

    // A parameter by value of a struct whose chain of two fields per level reaches the same struct 2^40 ways, with a size
    // that a kernel parameter may have (the fields overlap): KernelParameterShape.Classify walks every field to count
    // its arrays
    [Fact(Timeout = 60_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task RunGenerator_KernelParameterByValueOfAUnionChain_Completes()
    {
        var union = Chain("V", NullableDepth, "public int X;", static (name, below) =>
            $"[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] " +
            $"public struct {name} {{ [System.Runtime.InteropServices.FieldOffset(0)] public {below} A; " +
            $"[System.Runtime.InteropServices.FieldOffset(0)] public {below} B; }}");
        var source = $$"""
            using Kassyi.GSharp.Core;

            {{union}}

            public static partial class PlanGrowthKernels
            {
                [GpuKernel]
                public static void UnionByValueKernel(V{{NullableDepth}} data) { }
            }
            """;

        var (driver, _, diagnostics) = await Task.Run(() => GeneratorTestRunner.RunGenerator(source));

        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        AssertLauncherGenerated(run, "LaunchUnionByValueKernel");
    }

    // MemoB is reached below MemoA (through its array, where the plan stops at MemoA) and directly: the plan of the
    // direct MemoB is its own, not the one cut under MemoA
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_StructReachedBelowACutAndDirectly_PlansItAsItWouldAlone()
    {
        const string Source = """
            public struct MemoA { public MemoB B; }
            public struct MemoB { public MemoA[] Arr; }
            public struct MemoTop { public MemoA A; public MemoB B; }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);

        var alone = TransferPlanner.Plan(GetType(compilation, "MemoB"), s_cudaDialect);
        var top = TransferPlanner.Plan(GetType(compilation, "MemoTop"), s_cudaDialect);

        var members = top switch
        {
            TransferPlan.Convert convert => convert.Members,
            TransferPlan.Blit blit => blit.Members,
            _ => throw new Xunit.Sdk.XunitException($"Unexpected plan {top.GetType().Name}"),
        };
        Assert.Equal(alone, members.Single(static member => member.Name == "B").Plan);
    }

    [Fact(Timeout = 60_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task RunGenerator_KernelParameterNullableChainByValue_Completes()
    {
        var source = $$"""
            using Kassyi.GSharp.Core;

            {{NullableChain()}}

            public static partial class PlanGrowthKernels
            {
                [GpuKernel]
                public static void NullableByValueKernel(U{{NullableDepth}}? data) { }
            }
            """;

        var (driver, _, diagnostics) = await Task.Run(() => GeneratorTestRunner.RunGenerator(source));

        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        AssertLauncherGenerated(run, "LaunchNullableByValueKernel");
    }

    // The input tree names the kernel too, so only a method that the generator wrote shows that it handled the kernel
    private static void AssertLauncherGenerated(GeneratorDriverRunResult run, string launcher) =>
        Assert.Contains(
            run.GeneratedTrees.SelectMany(static tree => tree
                .GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()),
            method => method.Identifier.ValueText == launcher);

    private static INamedTypeSymbol GetType(Compilation compilation, string name) =>
        Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName(name));
}
