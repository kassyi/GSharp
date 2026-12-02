#nullable enable
using System.Globalization;

namespace Kassyi.GSharp.Tests.Infrastructure;

/// <summary>
/// Reads <c>tests/memory-budgets.yml</c>: one line
/// <c>&lt;test assembly name&gt;: &lt;MB&gt;[, stress &lt;MB&gt;[, large &lt;MB&gt;]]</c> per test assembly, with <c>#</c> comments and
/// blank lines.
/// </summary>
/// <remarks>
/// The first value is the budget of a run without Stress and Benchmark tests (<c>just test</c>); the optional
/// <c>stress</c> value applies from the moment a Stress or Benchmark test starts (the CI filter
/// <c>Category!=GpuExecution</c> runs them); the optional <c>large</c> value, which may follow <c>stress</c> or come
/// right after the first value, applies from the moment a <c>LargeMemory</c> test starts (a test whose peak is set by
/// the size it tests, run in a test host of its own by CI). A value is at most <see cref="MaxMegabytes"/>. Only this
/// flat subset of YAML is accepted:
/// <c>tests/Directory.Build.props</c> reads the same lines with regular expressions to set
/// <c>System.GC.HeapHardLimit</c>, so the format must stay one entry per line at column 0.
/// </remarks>
public static class MemoryBudgetFile
{
    /// <summary>
    /// The path of the budget file relative to the repository root.
    /// </summary>
    public const string RelativePath = "tests/memory-budgets.yml";

    /// <summary>
    /// The largest value of a budget, in MB (1 TiB); a larger one could wrap negative when multiplied to bytes.
    /// </summary>
    public const long MaxMegabytes = 1 << 20;

    private const string StressKeyword = "stress";
    private const string LargeKeyword = "large";

    /// <summary>
    /// Gets the absolute path of the budget file of this checkout.
    /// </summary>
    public static string FullPath => RepositoryPaths.Combine("tests", "memory-budgets.yml");

    /// <summary>
    /// Parses the text of a budget file.
    /// </summary>
    /// <param name="text">The file content.</param>
    /// <returns>The budgets per test assembly, in file order.</returns>
    /// <exception cref="FormatException">A line is not a comment, blank, or <c>name: MB[, stress MB[, large MB]]</c> with positive
    /// numbers, or a name repeats.</exception>
    public static IReadOnlyList<MemoryBudgetEntry> Parse(string text)
    {
        var entries = new List<MemoryBudgetEntry>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        int lineNumber = 0;
        foreach (ReadOnlySpan<char> rawLine in text.AsSpan().EnumerateLines())
        {
            lineNumber++;
            int hash = rawLine.IndexOf('#');
            ReadOnlySpan<char> line = (hash < 0 ? rawLine : rawLine[..hash]).TrimEnd();
            if (line.IsEmpty)
            {
                continue;
            }

            if (!TryParseLine(line, out ReadOnlySpan<char> name, out long megabytes, out long stressMegabytes, out long largeMegabytes))
            {
                throw new FormatException(
                    $"{RelativePath} line {lineNumber}: expected '<test assembly name>: <MB>[, stress <MB>[, large <MB>]]' "
                    + $"at column 0, got '{rawLine.TrimEnd()}'."
                );
            }

            string nameText = name.ToString();
            if (!names.Add(nameText))
            {
                throw new FormatException($"{RelativePath} line {lineNumber}: '{nameText}' is listed twice.");
            }

            entries.Add(new MemoryBudgetEntry(nameText, megabytes, stressMegabytes, largeMegabytes));
        }

        return entries;
    }

    // <name>: <MB>[, stress <MB>[, large <MB>]]
    private static bool TryParseLine(
        ReadOnlySpan<char> line,
        out ReadOnlySpan<char> name,
        out long megabytes,
        out long stressMegabytes,
        out long largeMegabytes)
    {
        stressMegabytes = 0;
        largeMegabytes = 0;
        megabytes = 0;
        int colon = line.IndexOf(':');
        name = colon < 0 ? [] : line[..colon];
        if (name.IsEmpty || name.Trim().Length != name.Length)
        {
            return false;
        }

        ReadOnlySpan<char> values = line[(colon + 1)..];
        int comma = values.IndexOf(',');
        if (!TryParseMegabytes((comma < 0 ? values : values[..comma]).Trim(), out megabytes))
        {
            return false;
        }

        if (comma < 0)
        {
            return true;
        }

        // "stress <MB>", "stress <MB>, large <MB>" or "large <MB>", in this order
        values = values[(comma + 1)..];
        comma = values.IndexOf(',');
        ReadOnlySpan<char> second = comma < 0 ? values : values[..comma];
        if (TryParseKeyword(second, LargeKeyword, out largeMegabytes))
        {
            return comma < 0;
        }

        if (!TryParseKeyword(second, StressKeyword, out stressMegabytes))
        {
            return false;
        }

        return comma < 0 || TryParseKeyword(values[(comma + 1)..], LargeKeyword, out largeMegabytes);
    }

    // "<keyword> <MB>"
    private static bool TryParseKeyword(ReadOnlySpan<char> part, string keyword, out long megabytes)
    {
        part = part.Trim();
        megabytes = 0;
        return part.StartsWith(keyword, StringComparison.Ordinal)
            && part.Length > keyword.Length
            && char.IsWhiteSpace(part[keyword.Length])
            && TryParseMegabytes(part[keyword.Length..].Trim(), out megabytes);
    }

    private static bool TryParseMegabytes(ReadOnlySpan<char> text, out long megabytes) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out megabytes)
        && megabytes is > 0 and <= MaxMegabytes;
}

/// <summary>
/// The memory budgets of one test assembly in <c>tests/memory-budgets.yml</c>.
/// </summary>
/// <param name="Name">The test assembly (project) name.</param>
/// <param name="Megabytes">The budget of a run without Stress and Benchmark tests, in MB.</param>
/// <param name="StressMegabytes">The budget once a Stress or Benchmark test has started, in MB; <c>0</c> when the
/// assembly has none (the first budget then applies throughout).</param>
/// <param name="LargeMegabytes">The budget once a <c>LargeMemory</c> test has started, in MB; <c>0</c> when the
/// assembly has none (the stress budget then applies to it).</param>
public readonly record struct MemoryBudgetEntry(
    string Name,
    long Megabytes,
    long StressMegabytes,
    long LargeMegabytes = 0);
