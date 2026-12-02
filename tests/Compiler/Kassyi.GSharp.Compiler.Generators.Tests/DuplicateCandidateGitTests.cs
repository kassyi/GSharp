#nullable enable
using System.Collections.Immutable;
using System.Linq;

namespace Kassyi.GSharp.Compiler.Generators.Tests;

/// <summary>The diff reader and the Markdown file of the <c>duplicate-candidates</c> mode.</summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public class DuplicateCandidateGitTests
{
    private const string Diff =
        "diff --git a/src/A.cs b/src/A.cs\n"
        + "index 111..222 100644\n"
        + "--- a/src/A.cs\n"
        + "+++ b/src/A.cs\n"
        + "@@ -3 +3,2 @@ class A\n"
        + "-    old\n"
        + "+    new one\n"
        + "+++ looks like a header but is an added line\n"
        + "@@ -10,0 +12 @@\n"
        + "+    after\n"
        + "diff --git a/src/Gone.cs b/src/Gone.cs\n"
        + "deleted file mode 100644\n"
        + "--- a/src/Gone.cs\n"
        + "+++ /dev/null\n"
        + "@@ -1,2 +0,0 @@\n"
        + "-x\n"
        + "-y\n"
        + "diff --git a/src/New.cs b/src/New.cs\n"
        + "--- /dev/null\n"
        + "+++ b/src/New.cs\n"
        + "@@ -0,0 +1,2 @@\n"
        + "+first\n"
        + "+second\n";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Parse_UnifiedDiff_ListsTheAddedLinesOfEachFile()
    {
        var files = UnifiedDiffLines.Parse(Diff);

        Assert.Equal([3, 4, 12], files["src/A.cs"].Order());
        Assert.Equal([1, 2], files["src/New.cs"].Order());
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Parse_DeletedFile_IsLeftOut()
    {
        Assert.Equal(["src/A.cs", "src/New.cs"], UnifiedDiffLines.Parse(Diff).Keys.Order());
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Parse_EmptyDiff_HasNoFiles()
    {
        Assert.Empty(UnifiedDiffLines.Parse(""));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Format_Candidates_WritesTheHeadingAndOneBlockPerAddedMethod()
    {
        var added = Method("B.cs", "Check", 4, "internal static bool Check()\n{\n}");
        var existing = Method("A.cs", "Check", 9, "internal static bool Check()\n{\n}");
        var twin = Method("C.cs", "Test", 2, "internal static bool Test()\n{\n}");

        var text = DuplicateCandidateReport.Format("12", "feat: title", [new DuplicateCandidate(added, [existing], [twin])]);

        Assert.Equal(
            "# PR #12: feat: title\n\n"
            + "### Added in the PR: B.cs:4 `Check`\n```csharp\ninternal static bool Check()\n{\n}\n```\n"
            + "Also added in the PR: C.cs:2 `Test`\n```csharp\ninternal static bool Test()\n{\n}\n```\n"
            + "Existing at the base: A.cs:9 `Check`\n```csharp\ninternal static bool Check()\n{\n}\n```\n",
            text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Format_MethodOfMoreThanSixtyLines_IsCut()
    {
        var longText = string.Join('\n', Enumerable.Range(1, 61).Select(static i => "line " + i));
        var added = Method("B.cs", "Long", 1, longText);

        var text = DuplicateCandidateReport.Format("1", "t", [new DuplicateCandidate(added, [added], [])]);

        Assert.Contains("line 60\n    // ... (cut)\n```", text, StringComparison.Ordinal);
        Assert.DoesNotContain("line 61", text, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("duplicate-candidates")]
    [InlineData("duplicate-candidates", "--base", "a", "--head", "b")]
    [InlineData("duplicate-candidates", "--base", "a", "--head", "b", "--out")]
    [InlineData("duplicate-candidates", "--bogus", "a", "--head", "b", "--out", "c")]
    public void Run_WrongCommandLine_FailsWithUsage(params string[] args)
    {
        var result = GeneratorRun.Run(args);

        Assert.Equal(Program.UsageExitCode, result.ExitCode);
        Assert.Contains("duplicate-candidates --base", result.StandardError, StringComparison.Ordinal);
    }

    private static MethodRecord Method(string path, string name, int line, string text) =>
        new(path, name, line, new NormalizedBody("shape", 30, false), [], text);
}
