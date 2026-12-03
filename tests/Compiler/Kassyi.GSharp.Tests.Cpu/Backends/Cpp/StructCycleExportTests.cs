using System.Linq;
using Kassyi.GSharp.Compiler.Aot;
using Kassyi.GSharp.Compiler.Dialects;
using Kassyi.GSharp.Compiler.Transpiler;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The record of a struct in a cycle of bodies cannot carry the bodies yet; it is failed with the reason, so that a
/// consumer reports it instead of failing in the C++ build.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class StructCycleExportTests
{
    private const string Source = """
        using Kassyi.GSharp.Core;

        public struct ExportCart { public float X; public ExportPolar Polar => new ExportPolar { R = X }; }
        public struct ExportPolar { public float R; public ExportCart Cart => new ExportCart { X = R }; }
        public struct ExportPlain { public float X; public float Twice => X * 2f; }

        public static partial class ExportKernels
        {
            [GpuDeviceFunction]
            public static float Run(float x)
            {
                var cart = new ExportCart { X = x };
                var plain = new ExportPlain { X = x };
                return cart.Polar.Cart.X + plain.Twice;
            }
        }
        """;

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CreateStructRecords_StructsInACycleOfBodies_AreFailedWithTheReason()
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var structs = new StructSourceCollector();
        _ = MethodTranspiler.GenerateCudaSource(
            MethodEmissionPlan.Create(declaration, model, isKernel: false),
            null,
            new StandardCppDialect(),
            out _,
            structs);

        var records = DeviceExportEmitter.CreateStructRecords(compilation, structs, structs);

        var cart = records.Single(static r => r.Id.EndsWith("ExportCart", System.StringComparison.Ordinal));
        var plain = records.Single(static r => r.Id.EndsWith("ExportPlain", System.StringComparison.Ordinal));
        Assert.True(cart.Cpp.Failed);
        Assert.Equal(DeviceExportEmitter.CycleOfBodiesMessage, cart.InternalError);
        Assert.False(plain.Cpp.Failed);
    }
}
