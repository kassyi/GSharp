#nullable enable
using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>Reads the lines a unified diff (<c>git diff -U0</c>) added to each file.</summary>
internal static class UnifiedDiffLines
{
    /// <summary>
    /// The 1-based line numbers, in the new version of each file, of the added lines. A hunk header
    /// <c>@@ -a,b +c,d @@</c> starts a run of added lines at <c>c</c> (with <c>-U0</c>, a hunk holds only changes, so
    /// its <c>+</c> lines are consecutive); a deleted file has the new name <c>/dev/null</c> and is left out.
    /// </summary>
    public static ImmutableDictionary<string, ImmutableHashSet<int>> Parse(string diff)
    {
        var files = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        HashSet<int>? current = null;
        var next = 0;
        var inHeader = false;
        foreach (var span in diff.AsSpan().EnumerateLines())
        {
            var line = span.ToString();
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                inHeader = true;
                current = null;
                next = 0;
            }
            else if (inHeader && line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                var name = line[4..];
                if (name == "/dev/null" || !name.StartsWith("b/", StringComparison.Ordinal))
                {
                    current = null;
                    continue;
                }

                name = name[2..];
                if (!files.TryGetValue(name, out current))
                {
                    current = [];
                    files.Add(name, current);
                }
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                inHeader = false;
                next = ReadNewStart(line);
            }
            else if (current is not null && next > 0 && line.StartsWith('+'))
            {
                current.Add(next++);
            }
        }

        var result = ImmutableDictionary.CreateBuilder<string, ImmutableHashSet<int>>(StringComparer.Ordinal);
        foreach (var pair in files)
        {
            result.Add(pair.Key, [.. pair.Value]);
        }

        return result.ToImmutable();
    }

    // "@@ -12,3 +15,4 @@ context" -> 15; 0 when the header is not in that form
    private static int ReadNewStart(string header)
    {
        var plus = header.IndexOf(" +", StringComparison.Ordinal);
        if (plus < 0)
        {
            return 0;
        }

        var start = plus + 2;
        var end = start;
        while (end < header.Length && char.IsAsciiDigit(header[end]))
        {
            end++;
        }

        return int.TryParse(header.AsSpan(start, end - start), out var number) ? number : 0;
    }
}
