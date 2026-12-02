#nullable enable
using System.Linq;
using System.Text;
using Xunit.Abstractions;

namespace Kassyi.GSharp.Compiler.Generators.Tests;

/// <summary>
/// The gate against copied helpers: the groups of methods of the compiler whose bodies are the same up to the names of
/// their parameters and locals must be the groups of <c>CompilerClones.expected.yml</c>, no more and no fewer.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class CompilerClonesTests(ITestOutputHelper output)
{
    private const string ExpectedFile = "CompilerClones.expected.yml";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CompilerSources_RepeatedBodies_MatchTheExpectedFile()
    {
        var yaml = CloneGroupFinder.Format(CloneGroupFinder.Scan(RepositoryPaths.CompilerProject));
        var actual = GroupLines(ReadLines(new StringReader(yaml)));
        var expectedPath = RepositoryPaths.Combine(
            "tests", "Compiler", "Kassyi.GSharp.Compiler.Generators.Tests", ExpectedFile);
        var expectedExists = File.Exists(expectedPath);
        var expected = expectedExists ? GroupLines(File.ReadLines(expectedPath)) : [];

        var added = actual.Where(line => !expected.Contains(line)).ToArray();
        var removed = expected.Where(line => !actual.Contains(line)).ToArray();
        if (expectedExists && added.Length == 0 && removed.Length == 0)
        {
            return;
        }

        var receivedPath = RepositoryPaths.Combine("tmp", "CompilerClones.received.yml");
        Directory.CreateDirectory(Path.GetDirectoryName(receivedPath) ?? ".");
        File.WriteAllText(receivedPath, yaml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        output.WriteLine("Received: " + receivedPath);

        var message = new StringBuilder();
        message.Append(expectedExists ? "" : "Missing expected file: " + expectedPath + "\n");
        foreach (var line in added)
        {
            message.Append("  + ").Append(line).Append('\n');
        }

        foreach (var line in removed)
        {
            message.Append("  - ").Append(line).Append('\n');
        }

        message.Append("A new group means a helper was copied: call the existing one instead. ");
        message.Append("A group that is gone means a copy was merged: remove its line from ").Append(ExpectedFile).Append(". ");
        message.Append("Received: ").Append(receivedPath);
        Assert.Fail(message.ToString());
    }

    private static IEnumerable<string> ReadLines(TextReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    // Every group is one line of the file; comments and blank lines say nothing
    private static HashSet<string> GroupLines(IEnumerable<string> lines) =>
        lines.Where(static line => line.StartsWith("- [", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
}
