#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Semantics;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;
using static Kassyi.GSharp.Tests.Shared.Layout.TypeLayoutTestHelper;

namespace Kassyi.GSharp.Tests.Shared.Layout;

/// <summary>
/// <see cref="UnalignedMemberPath"/>: the field of a packed struct that a reference must not be bound to, and the
/// aligned struct to bind instead.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class UnalignedMemberPathTests
{
    private const string Source = """
        using System.Runtime.InteropServices;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct Packed { public byte B; public int I; }

        public struct Plain { public byte B; public int I; }

        public struct Inner { public byte B; public int I; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct Outer { public byte A; public Inner In; }

        public static class Reads
        {
            public static int Run(Packed[] packed, Plain[] plain, Outer[] outer, ref Packed byRef, int i)
            {
                return packed[i].I + packed[i].B + plain[i].I + outer[i].In.I + outer[i].In.B + byRef.I;
            }
        }
        """;

    // The location expressions of Run, in the written order: packed[i].I, packed[i].B, plain[i].I, outer[i].In.I,
    // outer[i].In.B and byRef.I
    private static (SemanticModel Model, MemberAccessExpressionSyntax[] Locations) Parse()
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var tree = compilation.SyntaxTrees.Last();
        var locations = tree.GetRoot().DescendantNodes()
            .OfType<ReturnStatementSyntax>()
            .Single()
            .DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Where(static access => access.Parent is not MemberAccessExpressionSyntax)
            .ToArray();
        return (compilation.GetSemanticModel(tree), locations);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void UnalignedMemberPath_TryFind_PackedIntMember_ReturnsTheElement()
    {
        var (model, locations) = Parse();

        var found = UnalignedMemberPath.TryFind(locations[0], model, s_cudaDialect, out var path);

        Assert.True(found);
        Assert.IsType<ElementAccessExpressionSyntax>(path.Base);
        Assert.Equal(["I"], path.Members.Select(static field => field.Name));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1)] // a byte of a packed struct is aligned at any offset
    [InlineData(2)] // the same layout without Pack
    public void UnalignedMemberPath_TryFind_AlignedMember_ReturnsFalse(int index)
    {
        var (model, locations) = Parse();

        Assert.False(UnalignedMemberPath.TryFind(locations[index], model, s_cudaDialect, out _));
    }

    // In a struct constructor the member is named without a receiver (I) or through this; both are members of this, whose
    // value is the aligned struct to bind
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedMemberPath_TryFind_BareNameAndThisInConstructor_ReturnsTheStructItself()
    {
        const string ConstructorSource = """
            using System.Runtime.InteropServices;

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            public struct SelfWriter
            {
                public byte B;
                public int I;

                public SelfWriter(int n)
                {
                    B = 1;
                    I = n;
                    this.I = n;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(ConstructorSource);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var assignments = tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();

        var bare = UnalignedMemberPath.TryFind(assignments[1].Left, model, s_cudaDialect, out var barePath);
        var viaThis = UnalignedMemberPath.TryFind(assignments[2].Left, model, s_cudaDialect, out var thisPath);
        var aligned = UnalignedMemberPath.TryFind(assignments[0].Left, model, s_cudaDialect, out _);

        Assert.Equal((true, true, false), (bare, viaThis, aligned));
        Assert.Null(barePath.Base);
        Assert.Null(thisPath.Base);
        Assert.Equal(["I"], barePath.Members.Select(static field => field.Name));
    }

    // An auto-property, a member reached through a ref parameter and a vector component are members like a field: the
    // location is bound through the aligned struct around the unaligned member
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedMemberPath_TryFind_AutoPropertyRefRootAndVectorComponent_ReturnsThePath()
    {
        const string ExtraSource = """
            using System.Numerics;
            using System.Runtime.InteropServices;

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            public struct Extra { public byte A; public int P { get; set; } public int I; public Vector3 V; }

            public static class Stores
            {
                public static void Run(ref Extra p, Extra[] d)
                {
                    p.I = 1;
                    d[0].P = 2;
                    d[0].V.X = 3;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(ExtraSource);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var assignments = tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();

        var viaRef = UnalignedMemberPath.TryFind(assignments[0].Left, model, s_cudaDialect, out var refPath);
        var property = UnalignedMemberPath.TryFind(assignments[1].Left, model, s_cudaDialect, out var propertyPath);
        var component = UnalignedMemberPath.TryFind(assignments[2].Left, model, s_cudaDialect, out var componentPath);

        Assert.Equal((true, true, true), (viaRef, property, component));
        Assert.IsType<IdentifierNameSyntax>(refPath.Base);
        Assert.Equal(["I"], refPath.Members.Select(static member => member.Name));
        Assert.Equal(["P"], propertyPath.Members.Select(static member => member.Name));
        Assert.Equal(["V", "X"], componentPath.Members.Select(static member => member.Name));
    }

    // Outer is packed and holds Inner, whose int is aligned inside Inner: the unaligned field is In, so the base is the
    // element of the array and the members are In and I
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedMemberPath_TryFind_NestedPacked_ReturnsTheOutermostAlignedBase()
    {
        var (model, locations) = Parse();

        var found = UnalignedMemberPath.TryFind(locations[3], model, s_cudaDialect, out var path);

        Assert.True(found);
        Assert.IsType<ElementAccessExpressionSyntax>(path.Base);
        Assert.Equal(["In", "I"], path.Members.Select(static field => field.Name));
    }

    // A computed property is a call of its getter or setter, not a name that the path can select: it ends the path, and
    // the field that holds it is not bound as an unaligned base
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedMemberPath_TryFind_ComputedProperty_EndsThePath()
    {
        const string ComputedSource = """
            using System.Runtime.InteropServices;

            public struct ComputedInner
            {
                public int X;
                public int[] Raw;
                public int Twice => X * 2;
                public int Value { get => X; set => X = value; }
                public int[] Items => Raw;
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            public struct ComputedOuter { public byte A; public ComputedInner Inner; }

            public static class Stores
            {
                public static int Run(ComputedOuter[] d)
                {
                    d[0].Inner.X = 1;
                    d[0].Inner.Value = 2;
                    d[0].Inner.Value += 3;
                    return d[0].Inner.Twice + d[0].Inner.Items.Length;
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(ComputedSource);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var run = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(static m => m.Identifier.Text == "Run");
        var assignments = run.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
        var reads = tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(static access => access.Name.Identifier.Text is "Twice" or "Items")
            .ToArray();

        var field = UnalignedMemberPath.TryFind(assignments[0].Left, model, s_cudaDialect, out var fieldPath);
        var setter = UnalignedMemberPath.TryFind(assignments[1].Left, model, s_cudaDialect, out _);
        var compound = UnalignedMemberPath.TryFind(assignments[2].Left, model, s_cudaDialect, out _);
        var readTwice = UnalignedMemberPath.TryFind(reads[0], model, s_cudaDialect, out _);
        var readItems = UnalignedMemberPath.TryFind(reads[1], model, s_cudaDialect, out _);

        Assert.Equal((true, false, false, false, false), (field, setter, compound, readTwice, readItems));
        Assert.Equal(["Inner", "X"], fieldPath.Members.Select(static member => member.Name));
    }
}
