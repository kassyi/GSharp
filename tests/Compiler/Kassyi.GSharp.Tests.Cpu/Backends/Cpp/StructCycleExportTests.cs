using System.Linq;
using Kassyi.GSharp.Compiler.Aot;
using Kassyi.GSharp.Compiler.Dialects;
using Kassyi.GSharp.Compiler.Helpers;
using Kassyi.GSharp.Compiler.Models;
using Kassyi.GSharp.Compiler.Transpiler;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.GSharp.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The record of a struct in a cycle of bodies holds the text of the whole cycle (the definitions of every struct of
/// it, then every struct's bodies), so that a consumer that pastes either record first defines the cycle in order.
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

        public struct ExportOuterCart
        {
            public float X;
            public float RoundTrip => P.Back.X;
            private Inner P => new Inner { R = X };
            private struct Inner { public float R; public ExportOuterCart Back => new ExportOuterCart { X = R }; }
        }

        public static partial class ExportKernels
        {
            [GpuDeviceFunction]
            public static float Run(float x)
            {
                var cart = new ExportCart { X = x };
                var plain = new ExportPlain { X = x };
                return cart.Polar.Cart.X + plain.Twice;
            }

            [GpuDeviceFunction]
            public static float RunOuter(float x) => new ExportOuterCart { X = x }.RoundTrip;
        }
        """;

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CreateStructRecords_StructsInACycleOfBodies_EachHoldsTheWholeGroup()
    {
        var records = CreateRecords("Run");

        var cart = records.Single(static r => r.Id.EndsWith("ExportCart", StringComparison.Ordinal));
        var polar = records.Single(static r => r.Id.EndsWith("ExportPolar", StringComparison.Ordinal));
        var plain = records.Single(static r => r.Id.EndsWith("ExportPlain", StringComparison.Ordinal));
        foreach (var record in new[] { cart, polar })
        {
            Assert.False(record.Cpp.Failed);
            Assert.Empty(record.InternalError);
            AssertHoldsBothDefinitionsBeforeBothBodies(record.Cpp.Body, "ExportCart", "ExportPolar");
        }

        Assert.False(plain.Cpp.Failed);
        Assert.DoesNotContain("ExportCart", plain.Cpp.Body, StringComparison.Ordinal);
    }

    // [R8] The private nested struct of the cycle has a record of its own, and the record of the outer struct holds its
    // definition and bodies as well
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CreateStructRecords_CycleWithAPrivateNestedMember_EachHoldsTheWholeGroup()
    {
        var records = CreateRecords("RunOuter");

        var outer = records.Single(static r => r.Id == "T:ExportOuterCart");
        var inner = records.Single(static r => r.Id == "T:ExportOuterCart.Inner");
        foreach (var record in new[] { outer, inner })
        {
            Assert.False(record.Cpp.Failed);
            AssertHoldsBothDefinitionsBeforeBothBodies(record.Cpp.Body, "ExportOuterCart", "Inner");
        }
    }

    // The struct that no library function uses is rendered on its own: the cycle is written whole, in its stages
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void RenderStandalone_StructsInACycleOfBodies_WritesTheDeferredGroup()
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var model = compilation.GetSemanticModel(compilation.SyntaxTrees.Last());
        var cart = Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName("ExportCart"));

        var collector = StructTranspiler.RenderStandalone(cart, model, new StandardCppDialect(), static _ => { });

        Assert.Equal(2, collector.Discovered.Count);
        foreach (var part in collector.Discovered)
        {
            Assert.False(part.Failed);
            Assert.NotEmpty(part.DeferredText);
            Assert.Equal(2, part.CycleGroup.Length);
        }

        var records = DeviceExportEmitter.CreateStructRecords(compilation, collector, collector);
        Assert.Equal(2, records.Length);
        Assert.All(records, static r => AssertHoldsBothDefinitionsBeforeBothBodies(r.Cpp.Body, "ExportCart", "ExportPolar"));
    }

    // The guards of the definitions of both structs come before the guards of both bodies
    private static void AssertHoldsBothDefinitionsBeforeBothBodies(string body, string first, string second)
    {
        const string Define = "#define __GSHARP_STRUCT_";
        var lastDefinition = -1;
        var firstBodies = int.MaxValue;
        var definitions = 0;
        for (var at = body.IndexOf(Define, StringComparison.Ordinal); at >= 0;
             at = body.IndexOf(Define, at + 1, StringComparison.Ordinal))
        {
            var end = body.IndexOf('\n', at);
            var isBodies = body.IndexOf("_BODIES__", at, (end < 0 ? body.Length : end) - at, StringComparison.Ordinal) >= 0;
            if (isBodies)
            {
                firstBodies = Math.Min(firstBodies, at);
            }
            else
            {
                lastDefinition = at;
                definitions++;
            }
        }

        Assert.Contains(first + "_BODIES__", body, StringComparison.Ordinal);
        Assert.Contains(second + "_BODIES__", body, StringComparison.Ordinal);
        Assert.Equal(2, definitions);
        Assert.True(lastDefinition < firstBodies, body);
    }

    private static EquatableArray<DeviceExportRecord> CreateRecords(string function)
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == function);
        var structs = new StructSourceCollector();
        _ = MethodTranspiler.GenerateCudaSource(
            MethodEmissionPlan.Create(declaration, model, isKernel: false),
            null,
            new StandardCppDialect(),
            out _,
            structs);

        return DeviceExportEmitter.CreateStructRecords(compilation, structs, structs);
    }
}
