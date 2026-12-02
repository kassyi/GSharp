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
    [InlineData(5)] // a ref parameter is a pointer in C++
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
}
