#nullable enable
using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// The <c>duplicate-candidates</c> mode: for the pull request that went from <c>--base</c> to <c>--head</c>, lists the
/// methods it added to the compiler together with the existing methods that may be the same helper
/// (<see cref="DuplicateCandidateFinder"/>), as one Markdown file for a model to judge. The repository is the git
/// repository of the current folder.
/// <c>duplicate-candidates --base &lt;rev&gt; --head &lt;rev&gt; --out &lt;dir&gt; [--pr &lt;number&gt;] [--title &lt;text&gt;]</c>
/// writes <c>ctx-&lt;number&gt;.md</c> (<c>ctx-0.md</c> without <c>--pr</c>) only when there is a candidate, and prints one JSON
/// line to standard output: <c>{"added":n,"candidates":n,"file":"..."|null}</c>.
/// </summary>
public static class DuplicateCandidateReport
{
    private const string CompilerFolder = "src/Compiler/Kassyi.GSharp.Compiler/";
    private const int MaximumLines = 60;
    private const string Usage =
        "error : duplicate-candidates --base <rev> --head <rev> --out <dir> [--pr <number>] [--title <text>]";

    /// <summary>Runs the mode; <paramref name="args"/> excludes the mode name; <paramref name="repository"/> is the repository folder (the current folder when <c>null</c>). Returns the exit code.</summary>
    public static int Run(string[] args, TextWriter error, string? repository = null)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || args[i] is not ("--base" or "--head" or "--out" or "--pr" or "--title"))
            {
                error.WriteLine(Usage);
                return Program.UsageExitCode;
            }

            options[args[i]] = args[i + 1];
        }

        if (!options.TryGetValue("--base", out var baseRevision) || !options.TryGetValue("--head", out var headRevision)
            || !options.TryGetValue("--out", out var outputFolder))
        {
            error.WriteLine(Usage);
            return Program.UsageExitCode;
        }

        var number = options.GetValueOrDefault("--pr", "0");
        var title = options.GetValueOrDefault("--title", "");
        try
        {
            using var reader = new GitRevisionReader(repository);
            var finder = new DuplicateCandidateFinder(
                ReadBase(reader, baseRevision), path => reader.ReadFile(headRevision, path));
            var candidates = finder.Find(ReadChanged(reader, baseRevision, headRevision));
            string? file = null;
            if (candidates.Length > 0)
            {
                Directory.CreateDirectory(outputFolder);
                file = Path.Combine(outputFolder, "ctx-" + number + ".md");
                File.WriteAllText(file, Format(number, title, candidates), new UTF8Encoding(false));
            }

            Console.Out.WriteLine(
                "{\"added\":" + finder.AddedCount + ",\"candidates\":" + candidates.Length + ",\"file\":"
                + (file is null ? "null" : "\"" + System.Text.Json.JsonEncodedText.Encode(file) + "\"") + "}");
            return 0;
        }
        catch (GeneratorInputException ex)
        {
            error.WriteLine("error : " + ex.Message);
            return Program.InputErrorExitCode;
        }
    }

    /// <summary>One Markdown file: a heading for the pull request, then a block per added method with its candidates.</summary>
    internal static string Format(string number, string title, ImmutableArray<DuplicateCandidate> candidates)
    {
        var parts = new List<string> { "# PR #" + number + ": " + title + "\n\n" };
        for (var i = 0; i < candidates.Length; i++)
        {
            if (i > 0)
            {
                parts.Add("\n");
            }

            var added = candidates[i].Added;
            parts.Add($"### Added in the PR: {added.Path}:{added.Line} `{added.Name}`\n```csharp\n{Trim(added.Text)}\n```\n");
            foreach (var twin in candidates[i].SameChange)
            {
                parts.Add($"Also added in the PR: {twin.Path}:{twin.Line} `{twin.Name}`\n```csharp\n{Trim(twin.Text)}\n```\n");
            }

            foreach (var existing in candidates[i].Existing)
            {
                parts.Add($"Existing at the base: {existing.Path}:{existing.Line} `{existing.Name}`\n```csharp\n{Trim(existing.Text)}\n```\n");
            }
        }

        return string.Concat(parts);
    }

    private static string Trim(string source)
    {
        var lines = new List<string>();
        var cut = false;
        foreach (var line in source.AsSpan().EnumerateLines())
        {
            if (lines.Count == MaximumLines)
            {
                cut = true;
                break;
            }

            lines.Add(line.ToString());
        }

        return string.Join('\n', lines) + (cut ? "\n    // ... (cut)" : "");
    }

    private static IEnumerable<CloneSource> ReadBase(GitRevisionReader reader, string revision)
    {
        foreach (var path in reader.ListFiles(revision, CompilerFolder))
        {
            if (CloneGroupIndex.TryGetLabelPath(CompilerFolder, path, out _) && reader.ReadFile(revision, path) is { } text)
            {
                yield return new CloneSource(path, text);
            }
        }
    }

    private static IEnumerable<ChangedSource> ReadChanged(GitRevisionReader reader, string baseRevision, string headRevision)
    {
        var added = reader.AddedLines(baseRevision, headRevision, CompilerFolder);
        foreach (var pair in added)
        {
            if (pair.Key.EndsWith(".cs", StringComparison.Ordinal)
                && CloneGroupIndex.TryGetLabelPath(CompilerFolder, pair.Key, out _)
                && reader.ReadFile(headRevision, pair.Key) is { } text)
            {
                yield return new ChangedSource(pair.Key, text, pair.Value);
            }
        }
    }
}
