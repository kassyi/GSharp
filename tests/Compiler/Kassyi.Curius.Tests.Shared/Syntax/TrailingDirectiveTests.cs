#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Compiler.Transpiler.Managed;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Infrastructure;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Syntax;

[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Syntax)]
[Collection(TestCollections.GlobalStateSequential)]
public class TrailingDirectiveTests : TranspilerTestBase
{
    private static string GenerateManagedSource(string methodName)
    {
        var (_, tree, model) = RoslynTestUtility.GetKernelContext();
        var methodDecl = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .First(m => m.Identifier.Text == methodName);
        var plan = MethodEmissionPlan.Create(methodDecl, model, isKernel: true);
        return ManagedCSharpTranspiler.Generate(in plan);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(nameof(TrailingDirectiveKernels.TrailingPragmaNoBarrierKernel))]
    [InlineData(nameof(TrailingDirectiveKernels.TrailingPragmaWithBarrierKernel))]
    [InlineData(nameof(TrailingDirectiveKernels.TrailingPragmaLoopWithBarrierKernel))]
    public void TrailingPragma_ManagedCopy_NeverRestoresAWarningOfTheFileHeader(string kernelName)
    {
        var managed = GenerateManagedSource(kernelName);
        const string disableDirective = "#pragma warning disable CS0219";
        const string restoreDirective = "#pragma warning restore CS0219";

        // CS0219 is one of the warnings that the generated file disables at its top, so the copy keeps the user's
        // disable and writes no restore that would switch the warning on again for the rest of the file
        int disableCount = CountOccurrences(managed, disableDirective);
        int restoreCount = CountOccurrences(managed, restoreDirective);

        Assert.Equal(1, disableCount);
        Assert.Equal(0, restoreCount);

        // Guard against #if / #region directives leaking into managed source
        Assert.DoesNotContain("#if", managed);
        Assert.DoesNotContain("#endif", managed);
        Assert.DoesNotContain("#region", managed);
        Assert.DoesNotContain("#endregion", managed);
    }

    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(pattern, index, StringComparison.Ordinal)) != -1)
        {
            count++;
            index += pattern.Length;
        }

        return count;
    }
}
