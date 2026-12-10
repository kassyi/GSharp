#nullable enable
using Kassyi.GSharp.Compiler.NativeApi;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// The CUDA function fields of the launchers are not members of the user's kernel class: a static initializer of that
/// class that calls a launcher runs before the static field initializers of the generated part of the class, and would
/// read null fields. They are in the leaf class <c>__gsharp_functions</c> of the nested root class
/// <c>__gsharp_host</c>; the leaf has no static constructor and so initializes when its first field is read, and the
/// root has no static field.
/// </summary>
[Category(TestCategory.Compiler)]
public class CudaFunctionHolderTests
{
    private const string FieldPrefix = "__gsharp_hfunc_";

    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Generator/CudaFunctionHolder.cu.cs");

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaWrapper_FunctionFields_AreInTheNestedHolderClass()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cuda");

        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        var kernels = Assert.IsAssignableFrom<INamedTypeSymbol>(output.GetTypeByMetadataName("HolderTest.HolderKernels"));
        Assert.DoesNotContain(
            kernels.GetMembers().OfType<IFieldSymbol>(),
            static f => f.Name.StartsWith(FieldPrefix, StringComparison.Ordinal));
        var root = Assert.Single(kernels.GetTypeMembers("__gsharp_host"));
        Assert.Equal((Accessibility.Internal, true), (root.DeclaredAccessibility, root.IsStatic));
        Assert.Empty(root.GetMembers().OfType<IFieldSymbol>());
        var holder = Assert.Single(root.GetTypeMembers("__gsharp_functions"));
        Assert.Equal((Accessibility.Internal, true), (holder.DeclaredAccessibility, holder.IsStatic));
        var fields = holder.GetMembers()
            .OfType<IFieldSymbol>()
            .Select(static f => (f.Name, f.DeclaredAccessibility, f.IsStatic, f.IsReadOnly))
            .OrderBy(static f => f.Name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                (FieldPrefix + "FillKernel", Accessibility.Internal, true, true),
                (FieldPrefix + "ReadKernel", Accessibility.Internal, true, true),
                (FieldPrefix + "ReadKernel__gsharp_by_address", Accessibility.Internal, true, true),
            ],
            fields);
    }

    // The CPU dialect has no function fields: the root class holds only the error site table of the index checks
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CpuWrapper_NoFunctionFields_DeclaresNoFunctionsClass()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cpu");

        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        var kernels = Assert.IsAssignableFrom<INamedTypeSymbol>(output.GetTypeByMetadataName("HolderTest.HolderKernels"));
        var root = Assert.Single(kernels.GetTypeMembers("__gsharp_host"));
        Assert.Equal(["__gsharp_sites"], root.GetTypeMembers().Select(static t => t.Name).ToArray());
    }

    // A class with kernels and a [CudaImport] method gets the root class from two generated parts, the function leaf from
    // the kernel part and the module leaf from the [CudaImport] part; the two parts must declare the root alike (CS0262)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaWrapperAndCudaImportInOneClass_DeclareOneRootClass()
    {
        var compilation = RoslynTestUtility.CreateCompilation(
            s_source, RoslynTestUtility.ReadTestCase("Generator/CudaFunctionHolderImport.cs"));
        var (_, kernelOutput, _) = GeneratorTestRunner.RunGenerator(compilation, "Cuda");
        CSharpGeneratorDriver.Create(
                generators: [new CudaImportGenerator().AsSourceGenerator()],
                parseOptions: (CSharpParseOptions)kernelOutput.SyntaxTrees.First().Options)
            .RunGeneratorsAndUpdateCompilation(kernelOutput, out var output, out var diagnostics);

        var errors = diagnostics
            .Concat(output.GetDiagnostics())
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .Select(static d => d.ToString())
            .ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
        var kernels = Assert.IsAssignableFrom<INamedTypeSymbol>(output.GetTypeByMetadataName("HolderTest.HolderKernels"));
        var root = Assert.Single(kernels.GetTypeMembers("__gsharp_host"));
        Assert.Equal(2, root.DeclaringSyntaxReferences.Length);
        var leaves = root.GetTypeMembers().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("__gsharp_functions", leaves);
        Assert.Contains("__gsharp_modules", leaves);
    }

    // Every launcher names the field through the class and the holder
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaWrapper_LaunchersAndWarmups_ReadTheFieldsThroughTheHolder()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cuda");
        var wrapper = output.SyntaxTrees
            .Single(static t => t.FilePath.EndsWith("HolderKernels.g.cs", StringComparison.Ordinal))
            .ToString();

        Assert.Contains(
            "global::HolderTest.HolderKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_FillKernel.Resolve", wrapper,
            StringComparison.Ordinal);
        Assert.Contains(
            "global::HolderTest.HolderKernels.__gsharp_host.__gsharp_functions.__gsharp_hfunc_ReadKernel__gsharp_by_address.Resolve",
            wrapper, StringComparison.Ordinal);
        Assert.DoesNotContain("HolderKernels.__gsharp_hfunc_", wrapper, StringComparison.Ordinal);
    }
}
