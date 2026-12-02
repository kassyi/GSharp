#nullable enable
using System.Collections.Immutable;
using System.Linq;

namespace Kassyi.GSharp.Compiler.Generators.Tests;

/// <summary>
/// The rules that pick the existing methods a pull request may have copied. Each case of
/// <c>TestCases/Duplicates</c> is a small base and a small head (the files of the two versions); the lines the head
/// added are the lines of its files that the base file does not have.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public class DuplicateCandidateFinderTests
{
    private sealed record Outcome(int AddedCount, ImmutableArray<DuplicateCandidate> Candidates);

    private static Outcome Run(string caseName, bool reverseFiles = false)
    {
        var folder = RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "Duplicates", caseName);
        var baseFiles = ReadFolder(Path.Combine(folder, "Base"));
        var headFiles = ReadFolder(Path.Combine(folder, "Head"));
        var changed = headFiles
            .Select(pair => new ChangedSource(pair.Key, pair.Value, AddedLines(baseFiles.GetValueOrDefault(pair.Key), pair.Value)))
            .Where(file => !file.AddedLines.IsEmpty)
            .ToArray();
        if (reverseFiles)
        {
            // The files of a folder come in the order of the system: the result must not depend on it
            Array.Reverse(changed);
        }

        var finder = new DuplicateCandidateFinder(
            baseFiles.Select(pair => new CloneSource(pair.Key, pair.Value)),
            path => headFiles.GetValueOrDefault(path));
        var candidates = finder.Find(changed);
        return new Outcome(finder.AddedCount, candidates);
    }

    private static Dictionary<string, string> ReadFolder(string folder) =>
        Directory.GetFiles(folder, "*.cs").ToDictionary(static path => Path.GetFileName(path), File.ReadAllText);

    // Lines of the head that the base file does not hold: enough for the small inputs of the cases
    private static ImmutableHashSet<int> AddedLines(string? baseText, string headText)
    {
        var known = new HashSet<string>();
        foreach (var line in (baseText ?? "").AsSpan().EnumerateLines())
        {
            known.Add(line.Trim().ToString());
        }

        var added = ImmutableHashSet.CreateBuilder<int>();
        var number = 0;
        foreach (var line in headText.AsSpan().EnumerateLines())
        {
            number++;
            if (!known.Contains(line.Trim().ToString()))
            {
                added.Add(number);
            }
        }

        return added.ToImmutable();
    }

    private static string Describe(DuplicateCandidate candidate) =>
        candidate.Added.Path + ":" + candidate.Added.Name
        + " <- " + string.Join(", ", candidate.Existing.Select(static e => e.Path + ":" + e.Name))
        + " | " + string.Join(", ", candidate.SameChange.Select(static e => e.Path + ":" + e.Name));

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_MethodMovedToAnotherFile_IsNoCandidate()
    {
        var outcome = Run("Moved");

        Assert.Equal(0, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_CopyUnderTheSameNameWhileTheOldOneStays_IsACandidate()
    {
        var candidate = Assert.Single(Run("CopyWithSameName").Candidates);

        Assert.Equal("B.cs:Check <- A.cs:Check | ", Describe(candidate));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_CopyWithOtherNamesAndOtherLocals_IsACandidateByItsBody()
    {
        var candidate = Assert.Single(Run("CopyUnderOtherName").Candidates);

        Assert.Equal("B.cs:Tally <- A.cs:Check | ", Describe(candidate));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_CloseNameWhoseCandidateStaysAtTheHead_IsACandidate()
    {
        var candidate = Assert.Single(Run("CloseNameKept").Candidates);

        Assert.Equal("B.cs:UsedTypeKeys <- A.cs:UsedTypeNames | ", Describe(candidate));
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("CloseNameRemoved")]
    [InlineData("CloseNameChanged")]
    public void Find_CandidateTheChangeRemovedOrRewrote_IsDropped(string caseName)
    {
        var outcome = Run(caseName);

        Assert.True(outcome.AddedCount >= 1);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_AddedMethodCallsTheExistingOne_IsNoCandidate()
    {
        Assert.Empty(Run("CallsExisting").Candidates);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_SameCaseWithoutTheCall_IsACandidate()
    {
        var candidate = Assert.Single(Run("CallsExistingControl").Candidates);

        Assert.Equal("B.cs:ResolveUsedTypeCached <- A.cs:ResolveUsedType | ", Describe(candidate));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_ExistingMethodCallsTheAddedOne_IsNoCandidate()
    {
        Assert.Empty(Run("ExistingCallsAdded").Candidates);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_RecursiveAddedMethodOfTheSameName_IsNotTakenForACallToTheExistingOne()
    {
        var candidate = Assert.Single(Run("SameNameRecursive").Candidates);

        Assert.Equal("B.cs:Walk <- A.cs:Walk | ", Describe(candidate));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_OverloadBesideTheMethodInTheSameFile_IsNoCandidate()
    {
        var outcome = Run("OverloadInSameFile");

        Assert.Equal(1, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_BodyBelowTheMinimum_IsNotLookedAt()
    {
        var outcome = Run("BelowMinimum");

        Assert.Equal(0, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_UntouchedMethodOfAChangedFile_IsNotAnAddedMethod()
    {
        var outcome = Run("OnlyAddedLines");

        Assert.Equal(1, outcome.AddedCount);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_ParameterRenamedAndBodyEdited_IsNotAnAddedMethod()
    {
        var outcome = Run("EditedSignature");

        Assert.Equal(0, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_EditedMethodBesideANewOverload_CountsOnlyTheOverload()
    {
        var outcome = Run("EditedBodyBesideNewOverload");

        Assert.Equal(1, outcome.AddedCount);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_MethodWhoseBodyWasEditedUnderTheSameSignature_IsNotAnAddedMethod()
    {
        var outcome = Run("EditedBody");

        Assert.Equal(0, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_SameNameForwarderToAnotherClass_IsNoCandidate()
    {
        var outcome = Run("Forwarder");

        Assert.Equal(1, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_ForwardersOfCloseNamesToOneCallee_AreCandidates()
    {
        var candidate = Assert.Single(Run("ForwardersToOneCallee").Candidates);

        Assert.Equal("B.cs:RegisterUsedType <- A.cs:RegisterUsedStruct | ", Describe(candidate));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Find_FilesInEitherOrder_GiveTheCandidatesInPathOrder(bool reverseFiles)
    {
        var candidates = Run("SameChange", reverseFiles).Candidates.Select(Describe).ToArray();

        Assert.Equal(["A.cs:HasMarker <-  | B.cs:ContainsMarker", "B.cs:ContainsMarker <-  | A.cs:HasMarker"], candidates);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Find_TwoOverloadsWithOneBodyAddedToOneFile_AreNotCandidatesOfEachOther()
    {
        var outcome = Run("SameBodyOverloadsInOneFile");

        Assert.Equal(2, outcome.AddedCount);
        Assert.Empty(outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_OneBodyUnderTwoNamesInOneFile_ArePairedWithEachOther()
    {
        var candidates = Run("SameBodyDifferentNamesInOneFile").Candidates.Select(Describe).ToArray();

        Assert.Equal(["A.cs:ContainsMarker <-  | A.cs:HasMarker", "A.cs:HasMarker <-  | A.cs:ContainsMarker"], candidates);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_OneBodyUnderOneNameInTwoFiles_ArePairedWithEachOther()
    {
        var candidates = Run("SameBodySameNameInTwoFiles").Candidates.Select(Describe).ToArray();

        Assert.Equal(["A.cs:Check <-  | B.cs:Check", "B.cs:Check <-  | A.cs:Check"], candidates);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Find_ExistingMethodWithSignatureAndBodyEditedBesideANewOverload_CountsOnlyTheOverload()
    {
        var outcome = Run("RenamedExistingBesideNewOverload");

        Assert.Equal(1, outcome.AddedCount);
        var candidate = Assert.Single(outcome.Candidates);
        Assert.Contains("Check(int[] items)", candidate.Added.Text, StringComparison.Ordinal);
        Assert.Equal("D.cs", Assert.Single(candidate.Existing).Path);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Find_SameBodyWrittenTwiceInOneChange_IsACandidateOfEachOther()
    {
        var candidates = Run("SameChange").Candidates.Select(Describe).ToArray();

        Assert.Equal(["A.cs:HasMarker <-  | B.cs:ContainsMarker", "B.cs:ContainsMarker <-  | A.cs:HasMarker"], candidates);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("UsedTypeNames", "UsedTypeKeys", true)] // 2 shared of 4 words: exactly half
    [InlineData("UsedTypeNamesList", "UsedTypeKeys", false)] // 2 shared of 5 words
    [InlineData("IsUsed", "IsUsedType", false)] // one shared word is not enough, though it is half of the words
    [InlineData("GetUsedType", "HasUsedType", true)] // the generic words do not count, and the rest is equal
    [InlineData("IsReadyNow", "IsReadyLater", false)] // "Is" is generic: one shared word of three
    [InlineData("Check", "Check", true)]
    [InlineData("IsFoo", "HasBar", false)]
    public void AreNamesClose_PairOfNames_FollowsTheWordShare(string left, string right, bool expected)
    {
        Assert.Equal(expected, DuplicateCandidateFinder.AreNamesClose(left, right));
        Assert.Equal(expected, DuplicateCandidateFinder.AreNamesClose(right, left));
    }
}
