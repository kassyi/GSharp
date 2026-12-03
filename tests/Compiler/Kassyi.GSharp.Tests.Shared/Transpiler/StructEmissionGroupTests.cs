#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Kassyi.GSharp.Compiler.Transpiler;
using Kassyi.GSharp.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Transpiler;

/// <summary>
/// <see cref="StructOrdering.GetEmissionGroups(IEnumerable{INamedTypeSymbol}, Compilation)"/>: the structs that depend on
/// each other through a cycle are one group that defers its bodies; every other struct is a group of its own.
/// </summary>
[Category(TestCategory.Unit)]
public class StructEmissionGroupTests
{
    private static (ImmutableArray<StructEmissionGroup> Groups, Compilation Compilation) Group(
        string source,
        params string[] used)
    {
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var structs = used.Select(name => Assert.IsAssignableFrom<INamedTypeSymbol>(compilation.GetTypeByMetadataName(name)))
            .ToArray();
        return (StructOrdering.GetEmissionGroups(structs, compilation), compilation);
    }

    private static string[] Names(StructEmissionGroup group) => group.Structs.Select(static s => s.Name).ToArray();

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetEmissionGroups_GetterCycle_IsOneDeferredGroup()
    {
        const string Source = """
            public struct ProbeCart { public float X; public ProbePolar Polar => new ProbePolar { R = X }; }
            public struct ProbePolar { public float R; public ProbeCart Cart => new ProbeCart { X = R }; }
            """;

        var (groups, _) = Group(Source, "ProbeCart", "ProbePolar");

        var group = Assert.Single(groups);
        Assert.True(group.DefersBodies);
        Assert.Equal(["ProbeCart", "ProbePolar"], Names(group).Order());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetEmissionGroups_AcyclicChain_KeepsSingleInlineGroups()
    {
        const string Source = """
            public struct First { public int X; }
            public struct Second { public First A; }
            public struct Third { public Second B; }
            """;

        var (groups, _) = Group(Source, "Third", "Second", "First");

        Assert.Equal([false, false, false], groups.Select(static g => g.DefersBodies));
        Assert.Equal(["First", "Second", "Third"], groups.Select(static g => Names(g).Single()));
    }

    // A holds B by value and creates C, B creates C, C creates A: one cycle, in which the held B is defined before A
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetEmissionGroups_FieldInsideCycle_OrdersTheHeldStructFirst()
    {
        const string Source = """
            public struct CycleA { public CycleB Held; public CycleA(int n) { Held = default; var c = new CycleC(); } }
            public struct CycleB { public int V; public CycleC Make => new CycleC(); }
            public struct CycleC { public int V; public CycleC(int n) { var a = new CycleA(n); V = a.Held.V; } }
            """;

        var (groups, _) = Group(Source, "CycleA", "CycleB", "CycleC");

        var group = Assert.Single(groups);
        Assert.True(group.DefersBodies);
        // The edges of the bodies would put C, which B creates, first
        Assert.Equal(["CycleB", "CycleA", "CycleC"], Names(group));
    }
}
