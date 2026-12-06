#nullable enable
namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// The CUDA function fields of the launchers are not members of the user's kernel class: a static initializer of that
/// class that calls a launcher runs before the static field initializers of the generated part of the class, and would
/// read null fields. They are in the nested class <c>__gsharp_functions</c>, which has no static constructor and so
/// initializes when its first field is read.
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
        var holder = Assert.Single(kernels.GetTypeMembers("__gsharp_functions"));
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

    // The CPU dialect has no function fields: no holder class is declared
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CpuWrapper_NoFunctionFields_DeclaresNoHolderClass()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cpu");

        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        var kernels = Assert.IsAssignableFrom<INamedTypeSymbol>(output.GetTypeByMetadataName("HolderTest.HolderKernels"));
        Assert.Empty(kernels.GetTypeMembers("__gsharp_functions"));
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
            "HolderTest.HolderKernels.__gsharp_functions.__gsharp_hfunc_FillKernel.Resolve", wrapper,
            StringComparison.Ordinal);
        Assert.Contains(
            "HolderTest.HolderKernels.__gsharp_functions.__gsharp_hfunc_ReadKernel__gsharp_by_address.Resolve",
            wrapper, StringComparison.Ordinal);
        Assert.DoesNotContain("HolderKernels.__gsharp_hfunc_", wrapper, StringComparison.Ordinal);
    }
}
