#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Kassyi.GSharp.Compiler.Layout;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Xunit;
using static Kassyi.GSharp.Tests.Shared.Layout.TypeLayoutTestHelper;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// The layout of a struct is computed once per dialect: the time of <see cref="TypeLayoutCalculator.GetStructLayout"/>
/// follows the number of distinct structs, not the number of paths into them, and a struct that holds itself (CS0523)
/// keeps the layout it has without the table.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class StructLayoutCacheTests
{
    // D_n holds D_(n-1) twice: 2^n leaves, and 4^n visits when each level computes the layout of both fields from the
    // layout, the validation and the transfer class
    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task GetStructLayout_DiamondDepth20_Completes()
    {
        var source = new StringBuilder("public struct D0 { public int X; }\n");
        for (var level = 1; level <= 20; level++)
        {
            source.Append($"public struct D{level} {{ public D{level - 1} A; public D{level - 1} B; }}\n");
        }

        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        var head = GetType(compilation, "D20");

        var layout = await Task.Run(() => TypeLayoutCalculator.GetStructLayout(head, s_cudaDialect));

        Assert.Equal(4 * (1 << 20), layout.Device.Size);
    }

    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task GetStructLayout_ChainDepth200_Completes()
    {
        var source = new StringBuilder("public struct S0 { public int X; }\n");
        for (var level = 1; level <= 200; level++)
        {
            source.Append($"public struct S{level} {{ public S{level - 1} Inner; public int X; }}\n");
        }

        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        var head = GetType(compilation, "S200");

        var layout = await Task.Run(() => TypeLayoutCalculator.GetStructLayout(head, s_cpuDialect));

        Assert.Equal(4 * 201, layout.Device.Size);
        Assert.Equal(4 * 201, layout.Host.Size);
    }

    // U_n holds two U_(n-1)? at offset 0 of an explicit layout: each arm asks the transfer plan of the nullable, which
    // asks the plan of the struct inside, which asks it again for its own two arms
    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task GetStructLayout_NullableUnionChainDepth24_Completes()
    {
        var source = new StringBuilder();
        source.AppendLine("using System.Runtime.InteropServices;");
        source.AppendLine("public struct U0 { public int X; }");
        for (var level = 1; level <= 24; level++)
        {
            source.AppendLine("[StructLayout(LayoutKind.Explicit)]");
            source.AppendLine(
                $"public struct U{level} {{ [FieldOffset(0)] public U{level - 1}? A; [FieldOffset(0)] public U{level - 1}? B; }}");
        }

        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        var head = GetType(compilation, "U24");

        var layout = await Task.Run(() => TypeLayoutCalculator.GetStructLayout(head, s_cudaDialect));

        Assert.Equal(TransferClass.Identical, layout.Transfer);
    }

    // The same shape without an explicit layout: two nullable fields in sequence
    [Fact(Timeout = 30_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task GetStructLayout_NullableSequentialChainDepth24_Completes()
    {
        var source = new StringBuilder();
        source.AppendLine("public struct Q0 { public int X; }");
        for (var level = 1; level <= 24; level++)
        {
            source.AppendLine($"public struct Q{level} {{ public Q{level - 1}? A; public Q{level - 1}? B; }}");
        }

        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        var head = GetType(compilation, "Q24");

        var layout = await Task.Run(() => TypeLayoutCalculator.GetStructLayout(head, s_cudaDialect));

        Assert.Equal(TransferClass.Identical, layout.Transfer);
    }

    // A nullable of a struct that holds a CUDA float2: the value is 8-aligned on the device and 4-aligned on the host, so
    // it sits at another offset on each side and the struct converts
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetStructLayout_NullableOfAStructHoldingFloat2_Converts()
    {
        const string Source = """
            using Kassyi.GSharp.Core;
            public struct HoldsFloat2 { public Float2 V; }
            public struct HoldsNullable { public HoldsFloat2? N; }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var head = GetType(compilation, "HoldsNullable");

        var layout = TypeLayoutCalculator.GetStructLayout(head, s_cudaDialect);

        Assert.Equal(TransferClass.Convert, layout.Transfer);
    }

    // The issue's shape: a generic struct nested 70 levels deep as a kernel parameter
    [Fact(Timeout = 60_000)]
    [Scenario(TestScenario.Boundary)]
    public async Task RunGenerator_GenericParameterNested70_Completes()
    {
        var type = string.Concat(Enumerable.Repeat("W<", 70)) + "int" + string.Concat(Enumerable.Repeat(">", 70));
        var source = $$"""
            using Kassyi.GSharp.Core;

            public struct W<T> where T : struct { public T Inner; }

            public static partial class LayoutDepthKernels
            {
                [GpuKernel]
                public static void DeepGenericKernel({{type}}[] data) { }
            }
            """;

        var (driver, output, diagnostics) = await Task.Run(() => GeneratorTestRunner.RunGenerator(source));

        var run = driver.GetRunResult();
        Assert.All(run.Results, static result => Assert.Null(result.Exception));
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(
            output.SyntaxTrees,
            static tree => tree.ToString().Contains("DeepGenericKernel", System.StringComparison.Ordinal) &&
                           tree.FilePath != string.Empty);
    }

    // A<B<A<...>>> holds itself through B (CS0523): A is laid out one way on its own (16, B being cut at the second A)
    // and another way inside B (4, A being cut at the second B). The layout of A must not depend on which was asked first
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GetStructLayout_CyclicPairAskedFromTheOtherStruct_KeepsTheLayoutOfAskingAloneAsked()
    {
        const string Source = """
            public struct A { public B Held; }
            public struct B { public A Held; public int X1; public int X2; public int X3; }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var a = GetType(compilation, "A");
        var b = GetType(compilation, "B");

        var bFirst = TypeLayoutCalculator.GetStructLayout(b, s_cudaDialect);
        var aAfterB = TypeLayoutCalculator.GetStructLayout(a, s_cudaDialect);

        Assert.Equal((16, 16), (bFirst.Device.Size, aAfterB.Device.Size));
    }

    // The table holds a layout per dialect: the vector types of CUDA and of the C++ build differ in alignment
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetStructLayout_SameStructUnderTwoDialects_KeepsEachLayout()
    {
        var compilation = RoslynTestUtility.CreateCompilation("public struct V { public byte A; public Kassyi.GSharp.Core.Float2 B; }");
        var structType = GetType(compilation, "V");

        var cuda = TypeLayoutCalculator.GetStructLayout(structType, s_cudaDialect);
        var cpu = TypeLayoutCalculator.GetStructLayout(structType, s_cpuDialect);
        var cudaAgain = TypeLayoutCalculator.GetStructLayout(structType, s_cudaDialect);

        Assert.Equal((16, 8, 12, 4), (cuda.Device.Size, cuda.Device.Alignment, cpu.Device.Size, cpu.Device.Alignment));
        // The device layouts tell the dialects apart (16 and 8 against 12 and 4); the second CUDA call returns the same one
        Assert.Equal(cuda.Device, cudaAgain.Device);
    }

    // An editor replaces one syntax tree after another. The corlib symbols are shared by all those compilations, so a
    // table kept under the assembly of ValueTuple<S, int> would hold the tuple of every earlier compilation
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GetStructLayout_TupleOfStructAfterAnEdit_DoesNotKeepTheOldCompilation()
    {
        var (oldCompilation, edited) = LayOutTupleHolderBeforeAndAfterAnEdit();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(oldCompilation.IsAlive);
        GC.KeepAlive(edited);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Old, Compilation Edited) LayOutTupleHolderBeforeAndAfterAnEdit()
    {
        const string Source = "public struct S { public int X; } public struct H { public (S, int) T; }";
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var before = TypeLayoutCalculator.GetStructLayout(GetType(compilation, "H"), s_cudaDialect);

        var tree = compilation.SyntaxTrees[0];
        var editedTree = tree.WithChangedText(tree.GetText().Replace(Source.Length, 0, " // edited"));
        var edited = compilation.ReplaceSyntaxTree(tree, editedTree);
        var after = TypeLayoutCalculator.GetStructLayout(GetType(edited, "H"), s_cudaDialect);

        Assert.Equal(before.Device.Size, after.Device.Size);
        return (new WeakReference(compilation), edited);
    }

    // The type arguments of the outer type are not arguments of Outer<S>.Inner itself. A table kept under the library
    // assembly, which every edit shares, would hold the compilation of every earlier edit
    [Theory]
    [InlineData("Lib.Outer<S>.Inner")]
    [InlineData("Lib.Outer<S>.Mid.Inner")]
    [Scenario(TestScenario.SadPath)]
    public void GetStructLayout_NestedMetadataStructOfASourceStructAfterAnEdit_DoesNotKeepTheOldCompilation(string member)
    {
        var (oldCompilation, edited) = LayOutLibraryNestedHolderBeforeAndAfterAnEdit(member);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(oldCompilation.IsAlive);
        GC.KeepAlive(edited);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Old, Compilation Edited) LayOutLibraryNestedHolderBeforeAndAfterAnEdit(string member)
    {
        const string Library =
            "namespace Lib { public struct Outer<T> { public struct Inner { public T X; } " +
            "public struct Mid { public struct Inner { public T X; } } } }";
        var library = RoslynTestUtility.CreateCompilation(Library);
        using var image = new MemoryStream();
        Assert.True(library.Emit(image).Success);
        var reference = MetadataReference.CreateFromImage(image.ToArray());

        var source = $"public struct S {{ public int X; }} public struct H {{ public {member} M; }}";
        var compilation = RoslynTestUtility.CreateCompilation(source).AddReferences(reference);
        var before = TypeLayoutCalculator.GetStructLayout(GetType(compilation, "H"), s_cudaDialect);

        var tree = compilation.SyntaxTrees[0];
        var editedTree = tree.WithChangedText(tree.GetText().Replace(source.Length, 0, " // edited"));
        var edited = compilation.ReplaceSyntaxTree(tree, editedTree);
        var after = TypeLayoutCalculator.GetStructLayout(GetType(edited, "H"), s_cudaDialect);

        Assert.Equal(before.Device.Size, after.Device.Size);
        return (new WeakReference(compilation), edited);
    }

    private static INamedTypeSymbol GetType(Compilation compilation, string name) =>
        Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName(name));
}
