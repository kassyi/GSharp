#nullable enable
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Kassyi.GSharp.Compiler.Generators;
using Kassyi.GSharp.Tests.Shared.Transpiler.Ir;
using Xunit.Abstractions;

namespace Kassyi.GSharp.Tests.Cpu.Transpiler;

/// <summary>
/// The gate against copied helpers: the groups of methods of the compiler whose bodies are the same up to the names of
/// their parameters and locals must be the groups of <c>CompilerClones.expected.yml</c>, no more and no fewer.
/// </summary>
[Collection(TestCollections.CorpusScan)]
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Compiler)]
public class CompilerClonesTests(ITestOutputHelper output)
{
    private const string ExpectedFile = "CompilerClones.expected.yml";

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CompilerSources_RepeatedBodies_MatchTheExpectedFile()
    {
        var yaml = CloneGroupIndex.Format(CollectGroups());
        var actual = GroupLines(ReadLines(new StringReader(yaml)));
        var expectedPath = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.GSharp.Tests.Cpu", "Transpiler", ExpectedFile);
        var expectedExists = File.Exists(expectedPath);
        var expected = expectedExists ? GroupLines(File.ReadLines(expectedPath)) : [];

        var added = actual.Where(line => !expected.Contains(line)).ToArray();
        var removed = expected.Where(line => !actual.Contains(line)).ToArray();
        if (expectedExists && added.Length == 0 && removed.Length == 0)
        {
            return;
        }

        var receivedPath = IrExpectedFiles.ReceivedPath("CompilerClones", ".yml");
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

    // The trees of the full-source compilation the layer gate reads: nothing is parsed here
    private static ImmutableArray<ImmutableArray<string>> CollectGroups()
    {
        var compilerRoot = Path.GetFullPath(RepositoryPaths.CompilerProject);
        var index = new CloneGroupIndex();
        foreach (var tree in SharedCompilerFullSource.Get().SyntaxTrees)
        {
            if (!string.IsNullOrEmpty(tree.FilePath)
                && CloneGroupIndex.TryGetLabelPath(compilerRoot, Path.GetFullPath(tree.FilePath), out var label))
            {
                index.Add(label, tree.GetRoot());
            }
        }

        return index.ToGroups();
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
