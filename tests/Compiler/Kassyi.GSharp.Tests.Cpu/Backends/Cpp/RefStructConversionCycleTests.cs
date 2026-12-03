using System.Linq;
using Kassyi.GSharp.Compiler.Dialects;
using Kassyi.GSharp.Compiler.Transpiler;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// A ref struct in a cycle of bodies has the free function of its conversion declared in the definition stage, so that
/// a body of another struct of the cycle that calls it, and is written first, finds it declared.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class RefStructConversionCycleTests
{
    private const string Source = """
        using Kassyi.GSharp.Core;

        public ref struct RefValue
        {
            public int V;

            public static implicit operator RefValue(int v) => new RefValue { V = v };

            public RefCycleHolder Holder => new RefCycleHolder();
        }

        public struct RefCycleHolder
        {
            public int N;

            public int Make => ((RefValue)3).V;

            public RefValue Back => new RefValue();
        }

        public static partial class RefCycleKernels
        {
            [GpuDeviceFunction]
            public static int Run(int x)
            {
                var holder = new RefCycleHolder { N = x };
                return holder.Make + holder.N;
            }
        }
        """;

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_RefStructConversionInACycle_DeclaresTheFunctionBeforeTheBodies()
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var structs = new StructSourceCollector();

        var text = MethodTranspiler.GenerateCudaSource(
            MethodEmissionPlan.Create(declaration, model, isKernel: false),
            null,
            new StandardCppDialect(),
            out _,
            structs);

        // A declaration of the function (a line that ends in a semicolon), not only its body and its calls
        Assert.Matches(@"(?m)^__device__ inline [^\r\n]*op_uImplicit\([^)\r\n]*\);\r?$", text);
    }
}
