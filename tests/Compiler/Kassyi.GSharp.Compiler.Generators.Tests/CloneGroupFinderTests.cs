#nullable enable
using System.Collections.Immutable;
using System.Linq;

namespace Kassyi.GSharp.Compiler.Generators.Tests;

/// <summary>
/// The normalization of <see cref="CloneGroupFinder"/>: bodies that differ only in the names of their parameters and
/// locals are one group; a different callee, member or literal, a forwarding body and a small body are not.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public class CloneGroupFinderTests
{
    private const string CasesFolder = "TestCases/Clones/";

    private static string[][] Find(string fileName) => Find(fileName, fileName);

    private static string[][] Find(string fileName, string path) =>
        CloneGroupFinder
            .Find([new CloneSource(path, File.ReadAllText(RepositoryPaths.Combine(
                "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "Clones", fileName)))])
            .Select(static group => group.ToArray())
            .ToArray();

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_RenamedParametersAndLocals_AreOneGroup()
    {
        var groups = Find("RenamedLocals.cs");

        Assert.Equal(["RenamedLocals.cs:First.Sum", "RenamedLocals.cs:Second.Total"], Assert.Single(groups));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_DifferentCalledMethod_AreNotGrouped()
    {
        Assert.Empty(Find("DifferentCallee.cs"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_CallWhoseArgumentIsASwitchExpression_IsNotAForwarder()
    {
        var groups = Find("ForwarderWithLogic.cs");

        Assert.Equal(["ForwarderWithLogic.cs:First.Convert", "ForwarderWithLogic.cs:Second.Translate"], Assert.Single(groups));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_RenamedLocalFunction_IsTheSameGroup()
    {
        var groups = Find("LocalFunctionNames.cs");

        Assert.Contains(["LocalFunctionNames.cs:First.Run", "LocalFunctionNames.cs:Second.Run"], groups, new SequenceComparer());
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_DifferentMemberName_AreNotGrouped()
    {
        Assert.Empty(Find("MemberNames.cs"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_MemberNamedLikeALocal_IsNotRenumbered()
    {
        Assert.Empty(Find("MemberNamedLikeLocal.cs"));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_DifferentLiteral_AreNotGrouped()
    {
        Assert.Empty(Find("Literals.cs"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_ForwardingBodies_AreNotGrouped()
    {
        Assert.Empty(Find("Forwarders.cs"));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_BodiesBelowTheTokenLimit_AreNotGrouped()
    {
        Assert.Empty(Find("SmallBodies.cs"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_RenamedLambdaParameter_IsTheSameGroup()
    {
        var groups = Find("Lambdas.cs");

        Assert.Equal(["Lambdas.cs:First.CountReady", "Lambdas.cs:Second.CountReady"], Assert.Single(groups));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_RenamedPatternOutForForeachCatchAndLocalFunctionVariables_AreOneGroup()
    {
        var groups = Find("Binders.cs");

        Assert.Contains(["Binders.cs:First.Probe", "Binders.cs:Second.Probe"], groups, new SequenceComparer());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_ConstructorAccessorAndLocalFunction_AreGroupedByKind()
    {
        var groups = Find("Kinds.cs");

        Assert.Contains(["Kinds.cs:First.ctor", "Kinds.cs:Second.ctor"], groups, new SequenceComparer());
        Assert.Contains(["Kinds.cs:First.Doubled.get", "Kinds.cs:Second.Twice.get"], groups, new SequenceComparer());
        Assert.Contains(["Kinds.cs:First.Run.Step", "Kinds.cs:Second.Execute.Advance"], groups, new SequenceComparer());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_GroupsAndMembers_AreInOrdinalOrder()
    {
        var sources = new[]
        {
            new CloneSource("B.cs", File.ReadAllText(RepositoryPaths.Combine(
                "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "Clones", "SmallBodies.cs"))),
            new CloneSource("Z.cs", File.ReadAllText(RepositoryPaths.Combine(
                "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "Clones", "RenamedLocals.cs"))),
            new CloneSource("A.cs", File.ReadAllText(RepositoryPaths.Combine(
                "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "Clones", "RenamedLocals.cs"))),
        };

        var groups = CloneGroupFinder.Find(sources);

        var group = groups.Single(static g => g.Contains("A.cs:First.Sum"));
        Assert.Equal(["A.cs:First.Sum", "A.cs:Second.Total", "Z.cs:First.Sum", "Z.cs:Second.Total"], group.ToArray());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_PathsOfObjectFoldersAndGeneratedFiles_AreSkippedByTheScanner()
    {
        using var scratch = new ScratchDirectory();
        var text = File.ReadAllText(RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "Clones", "RenamedLocals.cs"));
        scratch.Write("Kept/A.cs", text);
        scratch.Write("obj/B.cs", text);
        scratch.Write("bin/C.cs", text);
        scratch.Write("StackLinqEmbedded/D.cs", text);
        scratch.Write("Kept/E.g.cs", text);

        var groups = CloneGroupFinder.Scan(scratch.Path);

        Assert.Equal(["Kept/A.cs:First.Sum", "Kept/A.cs:Second.Total"], Assert.Single(groups).ToArray());
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Analysis/A.cs", true)]
    [InlineData("A.cs", true)]
    [InlineData("StackLinqEmbedded/A.cs", false)]
    [InlineData("Analysis/obj/win/A.cs", false)]
    [InlineData("bin/A.cs", false)]
    [InlineData("Analysis/Objects/A.cs", true)]
    [InlineData("Analysis/A.g.cs", false)]
    [InlineData("../../Shared/Naming/A.cs", false)]
    public void TryGetLabelPath_SkippedAndOutsideFiles_AreRefused(string relative, bool kept)
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "clone-root"));
        var full = Path.GetFullPath(Path.Combine(root, relative));

        Assert.Equal(kept, CloneGroupIndex.TryGetLabelPath(root, full, out var label));
        if (kept)
        {
            Assert.Equal(relative, label);
        }
    }

    private sealed class SequenceComparer : IEqualityComparer<string[]>
    {
        public bool Equals(string[]? x, string[]? y) => x is not null && y is not null && x.SequenceEqual(y);

        public int GetHashCode(string[] obj) => obj.Length;
    }
}
