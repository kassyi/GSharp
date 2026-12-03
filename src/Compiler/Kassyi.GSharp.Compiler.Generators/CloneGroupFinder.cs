namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Finds methods, constructors, accessors and local functions whose bodies are the same after
/// <see cref="BodyNormalizer"/>: a helper copied from one file to another under new names. This reads and parses
/// the files; <see cref="CloneGroupIndex"/> takes trees that exist already.
/// </summary>
public static class CloneGroupFinder
{
    // The compiler is parsed with its own symbol, as the full-source compilation of the tests parses it
    internal static readonly CSharpParseOptions s_parseOptions =
        new(LanguageVersion.Preview, DocumentationMode.None, preprocessorSymbols: ["GSHARP_COMPILER"]);

    /// <summary>
    /// Groups the bodies of <paramref name="sources"/> that have the same normalized token sequence; see
    /// <see cref="CloneGroupIndex.ToGroups"/> for the form of a group.
    /// </summary>
    public static ImmutableArray<ImmutableArray<string>> Find(IEnumerable<CloneSource> sources)
    {
        var index = new CloneGroupIndex();
        foreach (var source in sources)
        {
            index.Add(source.Path, CSharpSyntaxTree.ParseText(source.Text, s_parseOptions).GetRoot());
        }

        return index.ToGroups();
    }

    /// <summary>
    /// Reads every <c>*.cs</c> file under <paramref name="root"/> except those in <c>obj</c>, <c>bin</c> or
    /// <c>StackLinqEmbedded</c> folders and the generated <c>*.g.cs</c>, and returns <see cref="Find"/> of them.
    /// </summary>
    public static ImmutableArray<ImmutableArray<string>> Scan(string root) => Find(Collect(root));

    // One file at a time: the result does not depend on the order, and the texts of the whole compiler need not be held at once
    private static IEnumerable<CloneSource> Collect(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (CloneGroupIndex.TryGetLabelPath(root, file, out var label))
            {
                yield return new CloneSource(label, File.ReadAllText(file));
            }
        }
    }
}
