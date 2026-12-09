#nullable enable
using System.Text;
using Kassyi.GSharp.Compiler.Analysis;

namespace Kassyi.GSharp.Tests.Shared.Analysis;

/// <summary>
/// The functions that can reach themselves are the ones that check the stack: a cycle of any length, a struct member,
/// a method of a constructed generic and a local function, and no function that only calls into a cycle or shares a
/// callee.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class RecursionCyclesTests
{
    private const string TestCase = "Analysis/RecursionCycleCases.cs";

    private static readonly CSharpCompilation s_compilation =
        RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(TestCase));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("SelfLoop")]
    [InlineData("PingA")]
    [InlineData("PingB")]
    [InlineData("RingA")]
    [InlineData("RingB")]
    [InlineData("RingC")]
    [InlineData("Count")]
    public void IsRecursive_FunctionInCycle_ReturnsTrue(string name) =>
        Assert.True(RecursionCycles.IsRecursive(Method(name), s_compilation));

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("EntersCycle")]
    [InlineData("Top")]
    [InlineData("Left")]
    [InlineData("Right")]
    [InlineData("Leaf")]
    [InlineData("Plain")]
    [InlineData("ThroughStructMember")]
    [InlineData("FunctionWithPlainLocal")]
    public void IsRecursive_FunctionOutsideEveryCycle_ReturnsFalse(string name) =>
        Assert.False(RecursionCycles.IsRecursive(Method(name), s_compilation));

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsRecursive_ConstructedGeneric_FollowsTheTypeArgument()
    {
        // Run<Down> -> Down.Next -> Run<Down>; Run<Stop> -> Stop.Next ends
        Assert.True(RecursionCycles.IsRecursive(Constructed("Run", "Down"), s_compilation));
        Assert.False(RecursionCycles.IsRecursive(Constructed("Run", "Stop"), s_compilation));
    }

    // Grow<int> -> Grow<Box<int>> -> ...: the walk ends at the repeated definition instead of building larger types
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsRecursive_NewConstructionAtEveryTurn_EndsAndFollowsTheDefinition()
    {
        Assert.True(RecursionCycles.IsRecursive(
                Method("Grow").Construct(s_compilation.GetSpecialType(SpecialType.System_Int32)), s_compilation));
        Assert.False(RecursionCycles.IsRecursive(Method("GrowEntry"), s_compilation));
        Assert.NotNull(RecursionCycles.Describe(Method("GrowKernel"), s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void HasRecursiveLocalFunction_LocalFunctionCallingItself_ReturnsTrue()
    {
        Assert.True(HasRecursiveLocal("FunctionWithLocalCycle"));
        Assert.False(HasRecursiveLocal("FunctionWithPlainLocal"));
        Assert.False(HasRecursiveLocal("Leaf"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Describe_KernelReachingCycle_NamesTheFunction()
    {
        Assert.Contains("RingB", RecursionCycles.Describe(Method("CycleKernel"), s_compilation));
        Assert.Contains("Run", RecursionCycles.Describe(Method("StaticAbstractCycleKernel"), s_compilation));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Describe_KernelWithoutCycle_ReturnsNull()
    {
        Assert.Null(RecursionCycles.Describe(Method("DiamondKernel"), s_compilation));
        Assert.Null(RecursionCycles.Describe(Method("StaticAbstractStopKernel"), s_compilation));
    }

    // A cycle and a chain of thousands of functions: the search is iterative (a recursive one would use up the stack) and
    // the components are found once, not once per function
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(3000, true)]
    [InlineData(3000, false)]
    public void IsRecursive_LongRingOrChain_FollowsTheComponent(int length, bool ring)
    {
        var source = new StringBuilder();
        source.AppendLine("using Kassyi.GSharp.Core;").AppendLine("namespace P;").AppendLine("public static class C {");
        for (var i = 0; i < length; i++)
        {
            var next = ring ? $"F{(i + 1) % length}(x - 1)" : i + 1 < length ? $"F{i + 1}(x)" : "x";
            source.AppendLine($"[GpuDeviceFunction] public static int F{i}(int x) => x == 0 ? 0 : {next};");
        }

        source.Append("[GpuKernel] public static void K(int[] a) { a[0] = F0(a[0]); } }");
        var compilation = RoslynTestUtility.CreateCompilation(source.ToString());
        IMethodSymbol Function(string name) =>
            compilation.GetSymbolsWithName(name, SymbolFilter.Member).OfType<IMethodSymbol>().Single();

        Assert.Equal(ring, RecursionCycles.IsRecursive(Function("F0"), compilation));
        Assert.Equal(ring, RecursionCycles.IsRecursive(Function($"F{length - 1}"), compilation));
        Assert.Equal(ring, RecursionCycles.Describe(Function("K"), compilation) != null);
    }

    private static IMethodSymbol Method(string name) =>
        s_compilation.GetSymbolsWithName(name, SymbolFilter.Member).OfType<IMethodSymbol>().Single();

    private static IMethodSymbol Constructed(string name, string typeArgument)
    {
        var definition = Method(name);
        var argument = s_compilation.GetSymbolsWithName(typeArgument, SymbolFilter.Type).OfType<ITypeSymbol>().Single();
        return definition.Construct(argument);
    }

    private static bool HasRecursiveLocal(string name)
    {
        var syntax = Method(name).DeclaringSyntaxReferences.Single().GetSyntax();
        var model = s_compilation.GetSemanticModel(syntax.SyntaxTree);
        return RecursionCycles.HasRecursiveLocalFunction(syntax, model);
    }
}
