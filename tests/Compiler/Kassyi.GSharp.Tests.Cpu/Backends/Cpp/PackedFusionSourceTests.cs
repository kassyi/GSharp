using System.Linq;
using Kassyi.GSharp.Compiler.Dialects;
using Kassyi.GSharp.Compiler.Transpiler;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The source of a fused StackLinq chain that is an array proxy at an odd offset of a packed struct is copied out through
/// the aligned struct around it, and the null check reads the copy, not a reference to the packed field.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class PackedFusionSourceTests
{
    private const string Source = """
        using System.Runtime.InteropServices;
        using Kassyi.GSharp.Core;
        using Kassyi.ZeroAlloc.Linq;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct FusionSource { public byte A; public int[] Items; }

        public static partial class FusionKernels
        {
            [GpuKernel]
            public static void SumKernel(FusionSource[] data, int[] result)
            {
                result[ThreadIndex.X] = data[0].Items.AsStackEnumerable().AsParallel().Sum();
            }
        }
        """;

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_FusedSourceInAPackedStruct_CopiesTheProxyThroughTheAlignedStruct()
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();

        var text = MethodTranspiler.GenerateCudaSource(
            MethodEmissionPlan.Create(declaration, model, isKernel: true),
            null,
            new GSharpCudaDialect(),
            out _,
            new StructSourceCollector());

        // The copy is read from the aligned struct that holds the proxy: auto raw = seq.<member>
        Assert.Matches(@"auto __gsharp_fusion_srcRaw = __gsharp_seq_\d+\.__gsharp_mb_Items;", text);
        Assert.DoesNotContain("auto&& __gsharp_fusion_src =", text, System.StringComparison.Ordinal);
    }

    private const string ComputedSource = """
        using System.Runtime.InteropServices;
        using Kassyi.GSharp.Core;
        using Kassyi.ZeroAlloc.Linq;

        public struct ComputedHolder
        {
            public int[] Raw;
            public int[] Items => Raw;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct ComputedFusion { public byte A; public ComputedHolder Inner; }

        public static partial class ComputedFusionKernels
        {
            [GpuKernel]
            public static void SumKernel(ComputedFusion[] data, int[] result)
            {
                result[ThreadIndex.X] = data[0].Inner.Items.AsStackEnumerable().AsParallel().Sum();
            }
        }
        """;

    // The source is a call of a getter: it is not selected by name from the aligned struct around it
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_FusedSourceThroughAComputedProperty_CallsTheGetter()
    {
        var compilation = RoslynTestUtility.CreateCompilation(ComputedSource);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();

        var text = MethodTranspiler.GenerateCudaSource(
            MethodEmissionPlan.Create(declaration, model, isKernel: true),
            null,
            new GSharpCudaDialect(),
            out _,
            new StructSourceCollector());

        Assert.Contains(".__gsharp_mb_Items()", text, System.StringComparison.Ordinal);
        Assert.DoesNotContain("__gsharp_fusion_srcRaw = __gsharp_seq_", text, System.StringComparison.Ordinal);
    }
}
