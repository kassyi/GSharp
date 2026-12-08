#nullable enable
using System;
using System.IO;
using System.Linq;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Tests.Shared.Helpers;

namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// An async kernel or device function, or one that calls one, has no stack form, native or managed: the reason is
/// <c>AsyncMethod</c>, named before the grid sync that the same function may hold (the async form is never copied).
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class AsyncStackEligibilityTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        File.ReadAllText(RepositoryPaths.Combine("tests", "Compiler", "Kassyi.GSharp.Tests.Cpu", "Analysis", "Cases",
            "AsyncStackEligibilityCases.cs")));

    private static (IMethodSymbol Symbol, MethodDeclarationSyntax Declaration, SemanticModel Model) Get(string name)
    {
        var type = s_compilation.GetTypeByMetadataName("AsyncStackEligibilityCases.Cases") ??
                   throw new InvalidOperationException("Type 'Cases' was not found.");
        var symbol = type.GetMembers(name).OfType<IMethodSymbol>().Single();
        var declaration = (MethodDeclarationSyntax)symbol.DeclaringSyntaxReferences[0].GetSyntax();
        return (symbol, declaration, s_compilation.GetSemanticModel(declaration.SyntaxTree));
    }

    // The kernel's own branch (an async kernel and one with an async local function) and the callee's branch are separate
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CallsAsyncBarrierKernel", NativeStackObstacle.AsyncMethod)]
    [InlineData("AsyncBarrierKernel", NativeStackObstacle.AsyncMethod)]
    [InlineData("LocalAsyncKernel", NativeStackObstacle.AsyncMethod)]
    [InlineData("CallsAsyncGridSyncKernel", NativeStackObstacle.AsyncMethod)]
    [InlineData("CallsPlainBarrierKernel", NativeStackObstacle.None)]
    internal void Classify_AsyncKernelOrCallee_NamesAsyncMethod(string name, NativeStackObstacle expected)
    {
        var (symbol, declaration, model) = Get(name);

        Assert.Equal(expected, NativeStackEligibility.Classify(symbol, declaration, model));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AsyncBarrierFunction", NativeStackObstacle.AsyncMethod)]
    [InlineData("AsyncGridSyncFunction", NativeStackObstacle.AsyncMethod)]
    [InlineData("PlainBarrierFunction", NativeStackObstacle.None)]
    internal void ClassifyDeviceFunction_AsyncFunction_NamesAsyncMethodBeforeGridSync(string name,
        NativeStackObstacle expected)
    {
        var (_, declaration, model) = Get(name);

        Assert.Equal(expected, NativeStackEligibility.ClassifyDeviceFunction(declaration, model));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("CallsAsyncBarrierKernel", "AsyncMethod")]
    [InlineData("AsyncBarrierKernel", "AsyncMethod")]
    [InlineData("LocalAsyncKernel", "AsyncMethod")]
    [InlineData("CallsAsyncGridSyncKernel", "AsyncMethod")]
    [InlineData("CallsPlainBarrierKernel", null)]
    public void FindKernelReason_AsyncKernelOrCallee_NamesAsyncMethod(string name, string? expected)
    {
        var (symbol, _, _) = Get(name);

        Assert.Equal(expected, ManagedStackEligibility.FindKernelReason(symbol, s_compilation)?.Name);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("AsyncBarrierFunction", "AsyncMethod")]
    [InlineData("AsyncGridSyncFunction", "AsyncMethod")]
    [InlineData("PlainBarrierFunction", null)]
    public void FindFunctionReason_AsyncFunction_NamesAsyncMethod(string name, string? expected)
    {
        var (symbol, _, _) = Get(name);

        Assert.Equal(expected, ManagedStackEligibility.FindFunctionReason(symbol, s_compilation)?.Name);
    }
}
