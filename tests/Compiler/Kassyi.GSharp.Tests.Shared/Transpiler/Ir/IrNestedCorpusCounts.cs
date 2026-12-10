#nullable enable

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Counts of the IR corpus tests with several outcomes per key, written as nested YAML so that the file and the method
/// are written once: a mapping per file, in it a mapping per method, in it one line per key with the outcomes that
/// have a count. Sorted by file, method and key; an outcome with no count and a key with none are not written. Like
/// <see cref="IrCorpusCounts"/>, a pull request that adds a method changes the lines of that method only. Two methods
/// of a file with the same name share one entry, their counts added.
/// </summary>
/// <param name="outcomes">The outcomes in the order they are written inside a key.</param>
internal sealed class IrNestedCorpusCounts(string[] outcomes)
{
    private readonly ConcurrentDictionary<(string File, string Method, string Key, int Outcome), int> _entries = new();

    /// <summary>
    /// Adds <paramref name="count"/> to <paramref name="outcome"/> of <paramref name="key"/> in
    /// <paramref name="method"/>; a count of zero adds nothing.
    /// </summary>
    public void Add(IrCorpusMethod method, string key, string outcome, int count)
    {
        if (count <= 0)
        {
            return;
        }

        _entries.AddOrUpdate((method.File, method.Method, key, OutcomeIndex(outcome)), count,
            (_, current) => current + count);
    }

    // The position of the outcome in the written order; a name that was not given is a mistake of the caller
    private int OutcomeIndex(string outcome)
    {
        var index = Array.IndexOf(outcomes, outcome);
        return index >= 0
            ? index
            : throw new ArgumentException("Unknown outcome " + outcome, nameof(outcome));
    }

    /// <summary>The keys that have a count, ordered by ordinal.</summary>
    public IEnumerable<string> Keys() =>
        _entries.Keys
            .Select(static entry => entry.Key)
            .Distinct()
            .OrderBy(static key => key, StringComparer.Ordinal);

    /// <summary>The sum of <paramref name="outcome"/> of <paramref name="key"/> over the whole corpus.</summary>
    public int Sum(string key, string outcome)
    {
        var index = OutcomeIndex(outcome);
        return _entries
            .Where(pair => pair.Key.Key == key && pair.Key.Outcome == index)
            .Sum(static pair => pair.Value);
    }

    /// <summary>The file: <paramref name="header"/> as <c>#</c> comment lines, then the nested entries.</summary>
    public string Render(IEnumerable<string> header)
    {
        var lines = header.Select(static line => line.Length == 0 ? "#" : "# " + line).ToList();
        foreach (var file in _entries
                     .GroupBy(static pair => pair.Key.File)
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            lines.Add(IrCorpusCounts.Quote(file.Key) + ":");
            foreach (var method in file
                         .GroupBy(static pair => pair.Key.Method)
                         .OrderBy(static group => group.Key, StringComparer.Ordinal))
            {
                lines.Add("  " + IrCorpusCounts.Quote(method.Key) + ":");
                foreach (var key in method
                             .GroupBy(static pair => pair.Key.Key)
                             .OrderBy(static group => group.Key, StringComparer.Ordinal))
                {
                    var fields = key
                        .OrderBy(static pair => pair.Key.Outcome)
                        .Select(pair => outcomes[pair.Key.Outcome] + ": " + pair.Value);
                    lines.Add("    " + IrCorpusCounts.Quote(key.Key) + ": {" + string.Join(", ", fields) + "}");
                }
            }
        }

        return string.Join("\n", lines) + "\n";
    }
}
