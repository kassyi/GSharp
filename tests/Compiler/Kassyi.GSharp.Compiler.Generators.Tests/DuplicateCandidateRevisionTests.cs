#nullable enable
using System.Diagnostics;
using System.Linq;
using System.Text.Json;

namespace Kassyi.GSharp.Compiler.Generators.Tests;

/// <summary>
/// The <c>duplicate-candidates</c> mode on a real git history made in a temporary folder: a base, a branch, a main that
/// moved on after the branch point, and the merge. The mode is asked for the merge commit as its head, as the weekly
/// review does, so what it reads is what main holds after the merge. The folders of <c>TestCases/DuplicateRevisions</c>
/// hold one commit each (<c>1-base</c>, <c>2-feature</c> on the branch, <c>3-main</c> on main); a file <c>X.cs.delete</c>
/// deletes <c>X.cs</c>.
/// </summary>
[Collection(TestCollections.GlobalStateSequential)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Unit)]
public class DuplicateCandidateRevisionTests
{
    private const string CompilerFolder = "src/Compiler/Kassyi.GSharp.Compiler/";

    private static readonly string[] s_repositoryLocationVariables =
    [
        "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_COMMON_DIR",
    ];

    private sealed record Outcome(int Added, int Candidates, string Context);

    private static Outcome Run(string scenario, bool inheritedGitDir = false)
    {
        var scenarioFolder = RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", "TestCases", "DuplicateRevisions", scenario);
        var repository = Path.Combine(Path.GetTempPath(), "duplicate-revisions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repository);
        try
        {
            Git(repository, "init", "-q", "-b", "main");
            Commit(repository, Path.Combine(scenarioFolder, "1-base"), "base");
            Git(repository, "checkout", "-q", "-b", "feature");
            Commit(repository, Path.Combine(scenarioFolder, "2-feature"), "feature");
            Git(repository, "checkout", "-q", "main");
            Commit(repository, Path.Combine(scenarioFolder, "3-main"), "main moved on");
            Git(repository, "merge", "-q", "--no-ff", "-m", "merge", "feature");

            var output = Path.Combine(repository, "out");
            var standardOutput = new StringWriter();
            var previous = Console.Out;
            var inherited = Environment.GetEnvironmentVariable("GIT_DIR");
            Console.SetOut(standardOutput);
            if (inheritedGitDir)
            {
                // What a git hook or an outer git command leaves in the environment: another repository, which does not exist here
                Environment.SetEnvironmentVariable("GIT_DIR", Path.Combine(repository, "not-the-repository"));
            }

            int exitCode;
            try
            {
                exitCode = DuplicateCandidateReport.Run(
                    ["--base", "HEAD^1", "--head", "HEAD", "--out", output, "--pr", "1", "--title", "t"], new StringWriter(), repository);
            }
            finally
            {
                Console.SetOut(previous);
                Environment.SetEnvironmentVariable("GIT_DIR", inherited);
            }

            Assert.Equal(0, exitCode);
            using var json = JsonDocument.Parse(standardOutput.ToString());
            var context = Path.Combine(output, "ctx-1.md");
            return new Outcome(
                json.RootElement.GetProperty("added").GetInt32(),
                json.RootElement.GetProperty("candidates").GetInt32(),
                File.Exists(context) ? File.ReadAllText(context) : "");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(repository, recursive: true);
        }
    }

    private static void Commit(string repository, string stepFolder, string message)
    {
        if (Directory.Exists(stepFolder))
        {
            foreach (var file in Directory.GetFiles(stepFolder))
            {
                var name = Path.GetFileName(file);
                var target = Path.Combine(repository, CompilerFolder, name.EndsWith(".delete", StringComparison.Ordinal) ? name[..^".delete".Length] : name);
                if (name.EndsWith(".delete", StringComparison.Ordinal))
                {
                    File.Delete(target);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target) ?? repository);
                    File.WriteAllText(target, File.ReadAllText(file));
                }
            }
        }

        Git(repository, "add", "-A");
        Git(repository, "commit", "-q", "--allow-empty", "-m", message);
    }

    private static void Git(string repository, params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        // A runner has no identity, and a test run started from a git hook or another git command inherits the
        // variables that point git at that repository
        foreach (var variable in s_repositoryLocationVariables)
        {
            info.Environment.Remove(variable);
        }

        // Only the settings below name the committer, whatever the machine has configured
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(repository, "no-global-git-config");

        string[] settings =
        [
            "-c", "user.name=tester", "-c", "user.email=tester@example.com", "-c", "commit.gpgsign=false",
            "-c", "core.autocrlf=false", "-c", "merge.ff=false", "-c", "user.useConfigOnly=true",
        ];
        foreach (var argument in settings.Concat(arguments))
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("git could not be started");
        var error = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "git " + string.Join(' ', arguments) + ": " + error.GetAwaiter().GetResult());
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Run_CandidateRemovedByMainAfterTheBranchPoint_IsNoCandidateAtTheMerge()
    {
        var outcome = Run("MainRemovedTheCandidate");

        Assert.Equal(1, outcome.Added);
        Assert.Equal(0, outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Run_MainChangedAnotherFileAfterTheBranchPoint_StillFindsTheCopyOfTheBranch()
    {
        var outcome = Run("MainChangedAnotherFile");

        Assert.Equal(1, outcome.Added);
        Assert.Equal(1, outcome.Candidates);
        Assert.Contains("`Tally`", outcome.Context, StringComparison.Ordinal);
        Assert.Contains("A.cs:", outcome.Context, StringComparison.Ordinal);
        Assert.DoesNotContain("`Unrelated`", outcome.Context, StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_RepositoryVariablesOfTheEnvironment_AreNotFollowed()
    {
        var outcome = Run("MainChangedAnotherFile", inheritedGitDir: true);

        Assert.Equal(1, outcome.Added);
        Assert.Equal(1, outcome.Candidates);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Run_FileRenamedAndEditedOnTheBranch_SeesTheMethodAddedToIt()
    {
        var outcome = Run("RenamedAndEditedFile");

        Assert.Equal(1, outcome.Added);
        Assert.Equal(1, outcome.Candidates);
        Assert.Contains("C.cs:", outcome.Context, StringComparison.Ordinal);
        Assert.Contains("D.cs:", outcome.Context, StringComparison.Ordinal);
    }
}
