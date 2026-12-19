using Kassyi.Curius.Compiler.Marshaling;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Verifies CURI0134: a <c>using</c> that runs a struct member whose managed copy Curius cannot
/// write, and the managed launch of the kernel that reaches it. A member that can be copied, and one that needs no
/// copy, report nothing, and the generated holder class sits beside the struct without changing it.
/// </summary>
[Category(TestCategory.Compiler)]
public class ManagedStructMemberCopyDiagnosticsTests
{
    private static readonly string s_id = CuriusDiagnostics.ManagedCopyOfStructMemberUnavailable.Id;

    private static readonly string s_source =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedStructMemberCopy.cu.cs");

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedCopyOfStructMemberUnavailable_Descriptor_IsAWarning()
    {
        Assert.Equal(DiagnosticSeverity.Warning,
            CuriusDiagnostics.ManagedCopyOfStructMemberUnavailable.DefaultSeverity);
    }

    // A using declaration (81, at the declaration), a using statement (89) and a Dispose that names a private method of
    // its struct (113). The copyable struct (102) and the Dispose without a macro (124) report nothing
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UnwritableCopy_Using_WarnsAtTheResource()
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cpu");

        Assert.Equal(
            [
                (DiagnosticOrigin.Analyzer, 81, 19, 81, 69),
                (DiagnosticOrigin.Analyzer, 89, 20, 89, 70),
                (DiagnosticOrigin.Analyzer, 113, 19, 113, 75)
            ],
            diagnostics.Ranges(s_id));
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CURI0048");
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task UnwritableCopy_Message_NamesTheMemberWhatItHoldsAndWhy()
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cpu");

        var fileLocal = Assert.Single(diagnostics, static d => d.Id == s_id && d is { StartLine: 81 });
        Assert.StartsWith("'StructMemberRepro.LocalGuard.Dispose()' holds an operator macro, which only the managed " +
                          "path's copy of it expands, and Curius cannot write that copy: it is a file-local type, which " +
                          "generated code cannot name. A kernel that reaches it cannot run on the managed path of the " +
                          "CPU dialect: its managed launch throws.", fileLocal.Message, StringComparison.Ordinal);

        var privateMember = Assert.Single(diagnostics, static d => d.Id == s_id && d is { StartLine: 113 });
        Assert.Contains("its body names 'Reset', which generated code outside the struct cannot reach",
            privateMember.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public async Task CudaBody_UnwritableCopy_ReportsNothing()
    {
        // The CUDA dialect transpiles the body to C++ and copies no C#
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cuda");

        Assert.Empty(diagnostics.Ranges(s_id));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("StructMemberRepro.FileLocalKernels", "Run", nameof(ManagedKernelMode.Unavailable))]
    [InlineData("StructMemberRepro.FileLocalKernels", "RunStatement", nameof(ManagedKernelMode.Unavailable))]
    [InlineData("StructMemberRepro.WritableKernels", "Run", nameof(ManagedKernelMode.Copy))]
    [InlineData("StructMemberRepro.PrivateCallKernels", "Run", nameof(ManagedKernelMode.Unavailable))]
    [InlineData("StructMemberRepro.PlainKernels", "Run", nameof(ManagedKernelMode.Copy))]
    public void ManagedMode_KernelThatReachesAMember_FollowsWhetherTheCopyCanBeWritten(string className, string kernel,
        string expected)
    {
        var host = CreateHost(className, kernel);

        Assert.Equal(expected, host.ManagedMode.ToString());
        Assert.Equal(expected == nameof(ManagedKernelMode.Unavailable), host.ManagedUnavailableReason is not null);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ManagedUnavailableReason_UnwritableCopy_NamesTheMemberAndWhy()
    {
        var reason = CreateHost("StructMemberRepro.PrivateCallKernels", "Run").ManagedUnavailableReason;

        Assert.NotNull(reason);
        Assert.StartsWith("Run cannot run on the managed path of the CPU dialect: it reaches " +
                          "'StructMemberRepro.PrivateCallGuard.Dispose()', which holds an operator macro, and Curius " +
                          "cannot write its managed copy: its body names 'Reset', which generated code outside the " +
                          "struct cannot reach (",
            reason, StringComparison.Ordinal);
        Assert.EndsWith(s_id + ").", reason, StringComparison.Ordinal);
    }

    // The holder is a class beside the struct; the struct is not partial and gains no member, and the kernel calls the
    // copy from a finally on a plain local
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Generator_CopyableDispose_WritesAHolderBesideTheUnchangedStruct()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cpu");

        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var holder = Assert.Single(output.SyntaxTrees,
            static t => t.FilePath.EndsWith("StructMemberRepro__WritableGuard.ManagedMembers.g.cs",
                StringComparison.Ordinal));
        var text = holder.GetText().ToString();
        Assert.Contains("namespace Kassyi.Curius.Generated.ManagedCopies", text, StringComparison.Ordinal);
        Assert.Contains("public static class __curius_managed_members_", text, StringComparison.Ordinal);
        Assert.Contains("(ref global::StructMemberRepro.WritableGuard __curius_copy_self)", text, StringComparison.Ordinal);

        var generated = string.Concat(output.SyntaxTrees.Select(static t => t.GetText().ToString()));
        Assert.DoesNotContain("partial struct WritableGuard", generated, StringComparison.Ordinal);
        var kernels = Assert.Single(output.SyntaxTrees,
            static t => t.FilePath.EndsWith("StructMemberRepro__WritableKernels.g.cs", StringComparison.Ordinal))
            .GetText().ToString();
        Assert.Contains("finally", kernels, StringComparison.Ordinal);
        Assert.Contains("global::Kassyi.Curius.Generated.ManagedCopies.__curius_managed_members_", kernels,
            StringComparison.Ordinal);
    }

    // The holder is managed C# that a project built with the managed path can call, so it is written wherever the managed
    // copies of device functions are: the CUDA dialect exports them with the device code (the default)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_CopyableDispose_CudaDialectWithExport_WritesTheHolderForConsumers()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cuda");

        Assert.Contains(output.SyntaxTrees,
            static t => t.FilePath.EndsWith("StructMemberRepro__WritableGuard.ManagedMembers.g.cs",
                StringComparison.Ordinal));
    }

    private static KernelHostModel CreateHost(string className, string kernel)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var method = compilation.GetTypeByMetadataName(className)?.GetMembers(kernel).OfType<IMethodSymbol>().Single()
                     ?? throw new InvalidOperationException(className);
        var model = compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);

        return KernelHostModel.Create(method, default, model);
    }
}
