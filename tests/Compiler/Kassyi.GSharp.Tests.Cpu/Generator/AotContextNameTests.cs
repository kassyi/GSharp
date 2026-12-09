using Kassyi.GSharp.Tests.Shared.Generator.AotContextName;

namespace Kassyi.GSharp.Tests.Shared.Generator;

/// <summary>
/// Verifies that two structs which would share one <c>AotContexts</c> name are reported instead of failing in the
/// generated code with CS0102.
/// </summary>
[Category(TestCategory.Compiler)]
public class AotContextNameTests
{
    // The sources are test cases that must not build with the test project, so they are read from TestCases. The
    // analyzer reports the second struct at its declaration; the generator reports nothing.
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("AotContextName_Namespaces.cs", "Cpu", 4, 30, 4, 34)]
    [InlineData("AotContextName_Namespaces.cs", "Cuda", 4, 30, 4, 34)]
    [InlineData("AotContextName_ContextSuffix.cs", "Cpu", 7, 19, 7, 22)]
    [InlineData("AotContextName_ContextSuffix.cs", "Cuda", 7, 19, 7, 22)]
    [InlineData("AotContextName_GenericNameCollision.cs", "Cpu", 6, 19, 6, 28)]
    [InlineData("AotContextName_GenericNameCollision.cs", "Cuda", 6, 19, 6, 28)]
    [InlineData("AotContextName_NestedArgumentNames.cs", "Cpu", 9, 19, 9, 23)]
    [InlineData("AotContextName_NestedArgumentNames.cs", "Cuda", 9, 19, 9, 23)]
    public async Task AotContext_StructsWithSameName_ReportsGSH0058(
        string file,
        string dialect,
        int startLine,
        int startColumn,
        int endLine, int endColumn)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", file));

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Equal(
            [(DiagnosticOrigin.Analyzer, startLine, startColumn, endLine, endColumn)],
            diagnostics.Ranges(GSharpDiagnostics.DuplicateAotContextName.Id));

        // The second struct gets no helper, so the generated code does not add CS0102 on top of the report.
        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Id == "CS0102");
    }

    // A struct used by several kernels keeps one readable name, and a generic struct appends its type argument.
    // The project builds only when the generated AotContexts members are unique.
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void AotContext_OneNameUsedTwice_KeepsReadableNames()
    {
        Assert.Equal("Pair", nameof(AotContextNameKernels.AotContexts.Pair));
        Assert.Equal("Box_Int32", nameof(AotContextNameKernels.AotContexts.Box_Int32));
    }

    // Box<int> and Box<long> declare different shadows, so no kernel class has to choose one construction; the same
    // holds for a struct in a class in a generic struct (S<int>.C.Leaf and S<long>.C.Leaf)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AotContextName_GenericConstructions.cs", "Cpu")]
    [InlineData("AotContextName_GenericConstructions.cs", "Cuda")]
    [InlineData("AotContextName_StructInClassInGenericStruct.cs", "Cpu")]
    [InlineData("AotContextName_StructInClassInGenericStruct.cs", "Cuda")]
    public async Task AotContext_TwoConstructionsOfOneGenericStruct_ReportsNothing(string file, string dialect)
    {
        var source = RoslynTestUtility.ReadTestCase(Path.Combine("Generator", file));

        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);
        Assert.Empty(diagnostics.Ranges(GSharpDiagnostics.DuplicateAotContextName.Id));

        var (_, output, _) = GeneratorTestRunner.RunGenerator(source, dialect);
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }
}
