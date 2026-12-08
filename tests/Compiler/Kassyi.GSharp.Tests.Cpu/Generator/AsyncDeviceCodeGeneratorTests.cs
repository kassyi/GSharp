#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kassyi.GSharp.Compiler.Instantiation;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Cpu.Generator;

/// <summary>
/// The kernels and device functions that are async, or hold an async local function or lambda, get no copy in any
/// dialect or barrier model: their builder would never run, and a copy would not give the value C# gives.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class AsyncDeviceCodeGeneratorTests
{
    private const string TestCase = "Generator/Cases/AsyncDeviceCodeCases.cs";

    private static string ReadCases() =>
        File.ReadAllText(RepositoryPaths.Combine("tests", "Compiler", "Kassyi.GSharp.Tests.Cpu", "Generator", "Cases",
            "AsyncDeviceCodeCases.cs"));

    // The device functions and kernels that are left out, by name
    private static readonly string[] s_leftOut =
    [
        "EmptyBuilderFunction", "StartedFunction", "ValueFunction", "ValueActiveMaskFunction", "ActiveMaskFunction",
        "BarrierFunction", "ValueTaskFunction", "AsyncVoidActiveMaskFunction", "AsyncVoidFunction", "AsyncKernel",
        "MacroFunction", "PartialSuspendingFunction", "PartialPlainFunction", "PartialMacroFunction", "GridSyncFunction", "AwaitFunction",
        "PragmaSuspendingFunction", "PragmaPlainFunction", "LocalFunctionKernel", "LambdaKernel", "AwaitSuspendingFunction",
        "AwaitUsingFunction"
    ];

    public static TheoryData<string, string?, string?> Configurations => new()
    {
        { "Cpu", null, null },
        { "Cpu", "Stack", null },
        { "Cpu", "Stack", "Stack" },
        { "Cuda", null, null },
        { "Cuda", "Stack", null },
        { "Cuda", "Stack", "Stack" },
    };

    private static async Task<(KernelDiagnosticsRun Run, string Generated)> RunAsync(
        string dialect, string? managedModel, string? nativeModel)
    {
        var options = new Dictionary<string, string>();
        if (managedModel is not null)
        {
            options["build_property.GSharpManagedBarrierModel"] = managedModel;
        }

        if (nativeModel is not null)
        {
            options["build_property.GSharpNativeBarrierModel"] = nativeModel;
        }

        var source = ReadCases();
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        var run = await KernelDiagnostics.RunCompilationAsync(compilation, dialect, options);
        var inputTrees = run.Input.SyntaxTrees.ToHashSet();
        var generated = string.Join(
            "\n",
            run.Output.SyntaxTrees.Where(tree => !inputTrees.Contains(tree)).Select(static tree => tree.ToString()));
        return (run, generated);
    }

    // CS0161 (no return value) and CS0029 (the returned value is not the task type) came from the copies of an async body
    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncForms_AnyConfiguration_GenerateC_SharpThatCompiles(
        string dialect, string? managedModel, string? nativeModel)
    {
        var (run, generated) = await RunAsync(dialect, managedModel, nativeModel);
        var inputTrees = run.Input.SyntaxTrees.ToHashSet();

        var errors = run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && !inputTrees.Contains(d.Location.SourceTree!))
            .Select(static d => $"{d.Id} {d.Location.GetLineSpan()}: {d.GetMessage()}")
            .ToList();

        Assert.Empty(errors);
        Assert.NotEmpty(generated);
    }

    // No copy of a left-out function is written: not the managed version, the state machine, the stack form or a body
    // in the native or CUDA text
    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncForms_AnyConfiguration_WriteNoCopyOfTheBody(
        string dialect, string? managedModel, string? nativeModel)
    {
        var (_, generated) = await RunAsync(dialect, managedModel, nativeModel);

        // Positive control: the same search finds the declaration and the body of a function that is not async, in the
        // native and CUDA text (a search in the wrong place would pass every DoesNotContain below)
        Assert.Contains("__PlainFunction(int __gsharp_id_0_t){", generated, StringComparison.Ordinal);
        Assert.Contains("__PlainFunction(int __gsharp_id_0_t);", generated, StringComparison.Ordinal);
        Assert.Contains("__PlainFunction(int ", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("PlainKernel_Source = @\"#error", generated, StringComparison.Ordinal);

        foreach (var name in s_leftOut)
        {
            Assert.DoesNotContain($"__gsharp_stackmodel_{name}", generated, StringComparison.Ordinal);
            Assert.DoesNotContain($"__gsharp_managed_{name}", generated, StringComparison.Ordinal);
            Assert.DoesNotContain($"{name}StateMachine", generated, StringComparison.Ordinal);
            // A declaration or a definition starts with the type of the first parameter; a call site passes a name. A
            // suspending signature appends the frame and root after t, so the closing parenthesis is not matched
            Assert.DoesNotContain($"__{name}(int ", generated, StringComparison.Ordinal);
            Assert.DoesNotContain($"__{name}(int* ", generated, StringComparison.Ordinal);
        }
    }

    // Each dialect states the failure as #error with the ID, so that a hidden diagnostic does not let the build through
    [Theory]
    [MemberData(nameof(Configurations))]
    [Scenario(TestScenario.SadPath)]
    public async Task AsyncForms_AnyConfiguration_StateGsh0046AsError(
        string dialect, string? managedModel, string? nativeModel)
    {
        var (run, generated) = await RunAsync(dialect, managedModel, nativeModel);

        Assert.Contains(": GSH0046:", generated, StringComparison.Ordinal);
        var failures = KernelDiagnostics.FindStatedFailures(run)
            .Where(static f => f.Failure.EndsWith("GSH0046", StringComparison.Ordinal))
            .Select(static f => f.Failure.Substring(f.Failure.LastIndexOf('(')))
            .Distinct()
            .Order()
            .ToList();

        // The 20 async places the analyzer names (the await of a suspending function is the analyzer's alone) and the two behind the pragma
        Assert.Equal(22, failures.Count);
    }

    // A function that suspends and is async keeps its state machine, with the reason AsyncMethod (not the failure of a
    // copy that was attempted): the function on the managed path, and the kernel that calls it on both paths
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public async Task StateMachineFallbacks_AsyncSuspendingFunctions_NameAsyncMethod()
    {
        var (_, generated) = await RunAsync("Cpu", "Stack", "Stack");

        Assert.DoesNotContain("StackFormGenerationFailed", generated, StringComparison.Ordinal);
        foreach (var name in new[] { "ActiveMask", "Barrier", "GridSync", "ValueTask" })
        {
            Assert.Matches($"// managed\t[^\r\n]*{name}Function\tAsyncMethod", generated);
            Assert.Matches($"// managed\t[^\r\n]*{name}Kernel\tAsyncMethod", generated);
            Assert.Matches($"// native\t[^\r\n]*{name}Kernel\tAsyncMethod", generated);
        }

        // A kernel that is async itself, or holds an async local function or lambda, is left out the same way on the managed
        // path (the native text of such a kernel is the #error itself)
        foreach (var kernel in new[] { "AsyncKernel", "LocalFunctionKernel", "LambdaKernel" })
        {
            Assert.Matches($"// managed\t[^\r\n]*{kernel}\tAsyncMethod", generated);
        }
    }

    // A call binds to the defining part of a partial method, and the declaration with the async modifier is the
    // implementing part: both parts give the same answer
    [Theory]
    [InlineData("PartialPlainFunction")]
    [InlineData("PartialSuspendingFunction")]
    [InlineData("PartialMacroFunction")]
    [Scenario(TestScenario.Boundary)]
    public void IsLeftOut_BothPartsOfAPartialAsyncMethod_AreLeftOut(string name)
    {
        var source = ReadCases();
        var compilation = RoslynTestUtility.CreateCompilationAt(TestCase, source);
        var type = Assert.IsAssignableFrom<INamedTypeSymbol>(
            compilation.GetTypeByMetadataName("Kassyi.GSharp.Tests.TestCases.AsyncDeviceCodeCases"));
        var definition = Assert.Single(type.GetMembers(name).OfType<IMethodSymbol>());
        var implementation = Assert.IsAssignableFrom<IMethodSymbol>(definition.PartialImplementationPart);

        Assert.True(AsyncDefinitions.IsLeftOut(definition, compilation));
        Assert.True(AsyncDefinitions.IsLeftOut(implementation, compilation));
    }
}
