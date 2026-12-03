#nullable enable
using System.Linq;
using Kassyi.GSharp.Compiler.Layout;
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

    private const string PropertyKinds = """
        using System.Runtime.InteropServices;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct PropKinds
        {
            public byte A;
            public int Auto { get; set; }
            public int InitOnly { get; init; }
            public int GetOnly { get; }
            public readonly int ReadOnly { get; }
            public int Keyword { get; set => field = value; }
            public int Computed => A;
        }
        """;

    private const string PropertyReads = """
        public static class PropReads
        {
            public static int Run(PropKinds[] d) =>
                d[0].Auto + d[0].InitOnly + d[0].GetOnly + d[0].ReadOnly + d[0].Keyword + d[0].Computed;
        }
        """;

    private static readonly string[] s_propertyNames = ["Auto", "InitOnly", "GetOnly", "ReadOnly", "Keyword", "Computed"];

    // The struct as source, and as a referenced assembly, which has no syntax: Roslyn imports its private backing fields
    // as well, so both answer in the same way
    private static (SemanticModel Model, MemberAccessExpressionSyntax[] Reads) ParsePropertyKinds(bool fromMetadata)
    {
        var consumerSource = fromMetadata ? PropertyReads : PropertyKinds + PropertyReads;
        var consumer = RoslynTestUtility.CreateCompilation(consumerSource);
        if (fromMetadata)
        {
            using var image = new System.IO.MemoryStream();
            var library = RoslynTestUtility.CreateCompilation(PropertyKinds);
            Assert.True(library.Emit(image).Success);
            consumer = consumer.AddReferences(MetadataReference.CreateFromImage(image.ToArray()));
        }

        Assert.DoesNotContain(consumer.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var tree = consumer.SyntaxTrees.Last();
        var reads = tree.GetRoot().DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Where(static access => access.Parent is not MemberAccessExpressionSyntax &&
                                    s_propertyNames.Contains(access.Name.Identifier.Text))
            .ToArray();
        return (consumer.GetSemanticModel(tree), reads);
    }

    private static bool HasLayoutSlot(SemanticModel model, MemberAccessExpressionSyntax access) =>
        model.GetSymbolInfo(access).Symbol is IPropertySymbol { ContainingType: { } owner } property &&
        TypeLayoutCalculator.GetStructLayout(owner, s_cudaDialect).DeviceFields
            .Any(field => SymbolEqualityComparer.Default.Equals(field.Member.Symbol, property));

    // The path keeps a property exactly where the layout gives it a slot and the device reads and writes it by name:
    // an auto-property of any accessor kind. A property with an accessor of its own is a call, and a computed one has
    // no slot at all
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void UnalignedMemberPath_TryFind_PropertyKinds_KeepOnlyThePropertiesThatTheDeviceStoresAsFields(bool fromMetadata)
    {
        var (model, reads) = ParsePropertyKinds(fromMetadata);

        var found = reads
            .Select(access => UnalignedMemberPath.TryFind(access, model, s_cudaDialect, out _))
            .ToArray();

        Assert.Equal(s_propertyNames, reads.Select(static access => access.Name.Identifier.Text));
        // The four auto-properties are at odd offsets and are bound. A property with accessors of its own (the field
        // keyword) and a computed one are read and written through member functions (PropertyAccessorCall), which a
        // member name cannot express: the path is not taken, although the field keyword property has a slot in the layout.
        // The two disagree by design; the accessor then runs on a misaligned this, as for any member function
        Assert.Equal([true, true, true, true, false, false], found);
        var slots = reads
            .Select(access => HasLayoutSlot(model, access))
            .ToArray();
        // A slot in the layout: every property that stores a value, the one with a setter of its own included
        Assert.Equal([true, true, true, true, true, false], slots);
    }
}
