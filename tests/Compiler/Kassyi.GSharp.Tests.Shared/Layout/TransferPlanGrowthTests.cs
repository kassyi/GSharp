#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Kassyi.GSharp.Compiler.Helpers;
using Kassyi.GSharp.Compiler.Layout;
using Kassyi.GSharp.Compiler.Marshaling;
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

    // A parameter by value of a struct whose chain of two fields per level reaches the same struct 2^40 ways, with a
    // size that a kernel parameter may have (the fields overlap): KernelParameterShape.Classify walks every field to
    // count its arrays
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

        var alone = PlanAlone(Source, "MemoB");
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

    // The chain of a struct that holds itself through an array (valid C#): the plan of such a struct is cut at the
    // inner occurrence, and a plan with a cut was not shared, so the plan of Q_n grew with 2^n again
    private const int CutDepth = 28;

    private const string SelfReferencing = "public struct Node { public int V; public Node[] Kids; }\r\n";

    private static string CutChain(string member) =>
        SelfReferencing + Chain("Q", CutDepth, "public Node N; public byte X;", (name, below) =>
            $"public struct {name} {{ public {below}{member} A; public {below}{member} B; }}");

    private static int CountDistinctNodes(TransferPlan plan)
    {
        var seen = new HashSet<TransferPlan>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<TransferPlan>();
        pending.Push(plan);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            switch (current)
            {
                case TransferPlan.Blit blit:
                    PushMembers(blit.Members, pending);
                    break;
                case TransferPlan.Convert convert:
                    PushMembers(convert.Members, pending);
                    break;
                case TransferPlan.ArrayView view:
                    pending.Push(view.Element);
                    break;
                case TransferPlan.Nullable nullable:
                    pending.Push(nullable.Value);
                    break;
            }
        }

        return seen.Count;
    }

    private static void PushMembers(EquatableArray<MemberPlan> members, Stack<TransferPlan> pending)
    {
        foreach (var member in members.AsImmutableArray())
        {
            pending.Push(member.Plan);
        }
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_ChainOverASelfReferencingStruct_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(CutChain(string.Empty));
        var head = GetType(compilation, $"Q{CutDepth}");

        var plan = await Task.Run(() => TransferPlanner.Plan(head, s_cudaDialect));

        Assert.IsType<TransferPlan.Convert>(plan);
        // One plan for each struct of the chain and the few below it, held twice by the level above: the tree has
        // 2^28 nodes
        Assert.InRange(CountDistinctNodes(plan), 1, 3 * CutDepth + 10);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_NullableChainOverASelfReferencingStruct_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(CutChain("?"));
        var head = GetType(compilation, $"Q{CutDepth}");

        var plan = await Task.Run(() => TransferPlanner.Plan(head, s_cudaDialect));

        Assert.IsType<TransferPlan.Convert>(plan);
        Assert.InRange(CountDistinctNodes(plan), 1, 4 * CutDepth + 10);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_GenericChainOverASelfReferencingStruct_Completes()
    {
        // Roslyn builds a new symbol for each field of a construction, so the plans are told apart by value
        var chain = new StringBuilder(SelfReferencing);
        chain.AppendLine("public struct G0<T> { public T N; public byte X; }");
        for (var i = 1; i <= CutDepth; i++)
        {
            chain.AppendLine($"public struct G{i}<T> {{ public G{i - 1}<T> A; public G{i - 1}<T> B; }}");
        }

        var source = chain.ToString();
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var head = GetType(compilation, $"G{CutDepth}`1").Construct(GetType(compilation, "Node"));

        var plan = await Task.Run(() => TransferPlanner.Plan(head, s_cudaDialect));

        Assert.IsType<TransferPlan.Convert>(plan);
        Assert.InRange(CountDistinctNodes(plan), 1, 3 * CutDepth + 10);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_GenericWrapperChainOverASelfReferencingStruct_Completes()
    {
        // W<W<...<Node>>> names the same definition at every level, as a plan of a struct of another definition does not
        var type = "Node";
        for (var i = 0; i < CutDepth; i++)
        {
            type = $"W<{type}>";
        }

        var source = SelfReferencing + "public struct W<T> { public T A; public T B; }\r\n" +
                     $"public struct Holder {{ public {type} Value; }}";
        var compilation = RoslynTestUtility.CreateCompilation(source);

        var plan = await Task.Run(() => TransferPlanner.Plan(GetType(compilation, "Holder"), s_cudaDialect));

        Assert.IsType<TransferPlan.Convert>(plan);
        Assert.InRange(CountDistinctNodes(plan), 1, 3 * CutDepth + 10);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task IsConverted_NullableChainOverASelfReferencingStruct_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(CutChain(string.Empty));
        var nullable = NullableOf(compilation, GetType(compilation, $"Q{CutDepth}"));

        var converted = await Task.Run(() => HostShadowStructs.IsConverted(nullable, s_cudaDialect));

        Assert.True(converted);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task DescribeLayoutDifference_NullableChainOverASelfReferencingStruct_Completes()
    {
        var compilation = RoslynTestUtility.CreateCompilation(CutChain(string.Empty));
        var nullable = NullableOf(compilation, GetType(compilation, $"Q{CutDepth}"));

        var reason = await Task.Run(() => TransferClassifier.DescribeLayoutDifference(nullable, s_cudaDialect));

        Assert.NotEmpty(reason);
    }

    [Fact(Timeout = 120_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task RunGenerator_KernelParameterNullableChainOverASelfReferencingStruct_Completes()
    {
        var source = $$"""
            using Kassyi.GSharp.Core;

            {{CutChain("?")}}

            public static partial class PlanGrowthKernels
            {
                [GpuKernel]
                public static void CutChainKernel(Q{{CutDepth}}?[] data) { }
            }
            """;

        var (driver, _, diagnostics) = await Task.Run(() => GeneratorTestRunner.RunGenerator(source));

        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        AssertLauncherGenerated(run, "LaunchCutChainKernel");
    }

    // A call after another one finds the plan of the first: the same instance, which a record compares by reference
    // before it compares its members
    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task Plan_SameTypeTwice_ReturnsTheSameInstance()
    {
        var compilation = RoslynTestUtility.CreateCompilation(CutChain(string.Empty));
        var head = GetType(compilation, $"Q{CutDepth}");

        var (first, second) = await Task.Run(() =>
            (TransferPlanner.Plan(head, s_cudaDialect), TransferPlanner.Plan(head, s_cudaDialect)));

        Assert.Same(first, second);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_SameStructUnderTwoDialects_KeepsEachPlan()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            "public struct V { public byte A; public Kassyi.GSharp.Core.Float2 B; }");
        var structType = GetType(compilation, "V");

        var cuda = TransferPlanner.Plan(structType, s_cudaDialect);
        var cpu = TransferPlanner.Plan(structType, s_cpuDialect);
        var cudaAgain = TransferPlanner.Plan(structType, s_cudaDialect);

        Assert.Equal((16, 12), (cuda.DeviceSize, cpu.DeviceSize));
        Assert.Same(cuda, cudaAgain);
    }

    // MemoA and MemoB hold each other through an array: whichever is reached first, the plan of the other below it is
    // cut at the first one, and the plan of the second member is its own
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("MemoB B; public MemoA A;")]
    [InlineData("MemoA A; public MemoB B;")]
    public void Plan_MutualRecursionEnteredFromEitherSide_MatchesThePlanAlone(string members)
    {
        var source =
            $"public struct MemoA {{ public MemoB B; }} public struct MemoB {{ public MemoA[] Arr; }} " +
            $"public struct MemoTop {{ public {members} }}";
        var compilation = RoslynTestUtility.CreateCompilation(source);

        var top = TransferPlanner.Plan(GetType(compilation, "MemoTop"), s_cudaDialect);

        var topMembers = Assert.IsType<TransferPlan.Convert>(top).Members.AsImmutableArray();
        Assert.Equal(PlanAlone(source, "MemoA"), topMembers.Single(static m => m.Name == "A").Plan);
        Assert.Equal(PlanAlone(source, "MemoB"), topMembers.Single(static m => m.Name == "B").Plan);
    }

    // M is planned first, with N<int[]> below it cut at M. Then N<int> is planned: N<int[]> grows out of it, so the
    // M below N<int> has to cut there, and may not take the plan that M had
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_GrowingGenericMetBeforeItsSmallerConstruction_MatchesThePlanAlone()
    {
        const string Source = """
            public struct N<T> { public N<T[]>[] Kids; public T Leaf; public M Side; }
            public struct M { public N<int[]>[] Held; }
            public struct Top { public M First; public N<int> Second; }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var top = TransferPlanner.Plan(GetType(compilation, "Top"), s_cudaDialect);

        var second = Assert.IsType<TransferPlan.Convert>(top).Members.AsImmutableArray()
            .Single(static m => m.Name == "Second").Plan;
        var aloneCompilation = RoslynTestUtility.CreateCompilation(Source);
        var nOfInt = GetType(aloneCompilation, "N`1")
            .Construct(aloneCompilation.GetSpecialType(SpecialType.System_Int32));
        Assert.Equal(TransferPlanner.Plan(nOfInt, s_cudaDialect), second);
        // The plan of M alone is not the one below N<int>
        var side = Assert.IsType<TransferPlan.Convert>(second).Members.AsImmutableArray()
            .Single(static m => m.Name == "Side").Plan;
        Assert.NotEqual(PlanAlone(Source, "M"), side);
    }

    // The plan of a struct in a compilation of its own: the plans are kept per symbol, so a plan taken from the
    // compilation that was planned around it would be the one it is compared with
    private static TransferPlan PlanAlone(string source, string name) =>
        TransferPlanner.Plan(GetType(RoslynTestUtility.CreateCompilation(source), name), s_cudaDialect);

    private static INamedTypeSymbol NullableOf(Compilation compilation, ITypeSymbol value) =>
        compilation.GetSpecialType(SpecialType.System_Nullable_T).Construct(value);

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
