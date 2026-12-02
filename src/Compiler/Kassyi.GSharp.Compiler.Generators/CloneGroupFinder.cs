namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Finds methods, constructors, accessors and local functions whose bodies are the same after
/// <see cref="BodyNormalizer"/>: a helper copied from one file to another under new names.
/// </summary>
public static class CloneGroupFinder
{
    /// <summary>
    /// The fewest tokens a normalized body must have to be compared. A guard or a getter below this size is written
    /// the same way by chance and costs nothing to write again; from this size on a body carries a decision worth
    /// keeping in one place.
    /// </summary>
    public const int MinimumTokens = 25;

    private const int CollectEveryFiles = 10;

    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview, DocumentationMode.None);

    private static readonly string[] s_skippedFolders = ["obj", "bin", "StackLinqEmbedded"];

    /// <summary>
    /// Groups the bodies of <paramref name="sources"/> that have the same normalized token sequence. A group has two or
    /// more members, written <c>path:Type.Member</c> (a local function <c>path:Type.Member.Local</c>, an accessor
    /// <c>path:Type.Property.get</c>, a constructor <c>path:Type.ctor</c>); members and groups are in ordinal order.
    /// </summary>
    public static ImmutableArray<ImmutableArray<string>> Find(IEnumerable<CloneSource> sources)
    {
        var byShape = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var processed = 0;
        foreach (var source in sources)
        {
            // The trees of the files already read are garbage, but the large ones sit in the large object heap, which only a
            // full collection frees: without this the scan of the compiler holds tens of megabytes of dead trees at its peak
            if (++processed % CollectEveryFiles == 0)
            {
                GC.Collect();
            }

            var root = CSharpSyntaxTree.ParseText(source.Text, s_parseOptions).GetRoot();
            foreach (var node in root.DescendantNodes())
            {
                var body = BodyOf(node);
                if (body is null)
                {
                    continue;
                }

                var normalized = BodyNormalizer.Normalize(node, body);
                if (normalized.TokenCount < MinimumTokens || normalized.IsForwarder)
                {
                    continue;
                }

                if (!byShape.TryGetValue(normalized.Shape, out var labels))
                {
                    labels = [];
                    byShape.Add(normalized.Shape, labels);
                }

                labels.Add(source.Path + ":" + LabelOf(node));
            }
        }

        var groups = new List<ImmutableArray<string>>();
        foreach (var labels in byShape.Values)
        {
            if (labels.Count >= 2)
            {
                labels.Sort(StringComparer.Ordinal);
                groups.Add([.. labels]);
            }
        }

        groups.Sort(static (left, right) => string.CompareOrdinal(string.Join('\n', left), string.Join('\n', right)));
        return [.. groups];
    }

    /// <summary>
    /// Reads every <c>*.cs</c> file under <paramref name="root"/> except those in <c>obj</c>, <c>bin</c> or
    /// <c>StackLinqEmbedded</c> folders and the generated <c>*.g.cs</c>, and returns <see cref="Find"/> of them.
    /// </summary>
    public static ImmutableArray<ImmutableArray<string>> Scan(string root)
    {
        return Find(Collect(root, ""));
    }

    /// <summary>Writes <paramref name="groups"/> as the YAML list of the expected file: one group per line.</summary>
    public static string Format(ImmutableArray<ImmutableArray<string>> groups)
    {
        var lines = new List<string>
        {
            "# Bodies that are the same up to the names of their parameters and locals (at least "
                + MinimumTokens + " tokens, not a forwarding call).",
            "# A new group means a helper was copied: call the existing one. A removed group means a copy was merged: delete its line.",
        };
        foreach (var group in groups)
        {
            lines.Add("- [\"" + string.Join("\", \"", group) + "\"]");
        }

        return string.Join('\n', lines) + "\n";
    }

    // Read one file at a time: the result does not depend on the order, and the texts of the whole compiler need not be held at once
    private static IEnumerable<CloneSource> Collect(string directory, string prefix)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.cs"))
        {
            var name = Path.GetFileName(file);
            if (!name.EndsWith(".g.cs", StringComparison.Ordinal))
            {
                yield return new CloneSource(prefix + name, File.ReadAllText(file));
            }
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(child);
            if (Array.IndexOf(s_skippedFolders, name) < 0)
            {
                foreach (var source in Collect(child, prefix + name + "/"))
                {
                    yield return source;
                }
            }
        }
    }

    private static SyntaxNode? BodyOf(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody,
        ConstructorDeclarationSyntax constructor => (SyntaxNode?)constructor.Body ?? constructor.ExpressionBody,
        AccessorDeclarationSyntax accessor => (SyntaxNode?)accessor.Body ?? accessor.ExpressionBody,
        LocalFunctionStatementSyntax local => (SyntaxNode?)local.Body ?? local.ExpressionBody,
        PropertyDeclarationSyntax property => property.ExpressionBody,
        IndexerDeclarationSyntax indexer => indexer.ExpressionBody,
        _ => null,
    };

    private static string LabelOf(SyntaxNode node)
    {
        switch (node)
        {
            case MethodDeclarationSyntax method:
                return TypePath(node) + method.Identifier.Text;
            case ConstructorDeclarationSyntax:
                return TypePath(node) + "ctor";
            case PropertyDeclarationSyntax property:
                return TypePath(node) + property.Identifier.Text + ".get";
            case IndexerDeclarationSyntax:
                return TypePath(node) + "this[].get";
            case AccessorDeclarationSyntax accessor:
                var ownerName = accessor.Parent?.Parent switch
                {
                    PropertyDeclarationSyntax property => property.Identifier.Text,
                    EventDeclarationSyntax eventDeclaration => eventDeclaration.Identifier.Text,
                    IndexerDeclarationSyntax => "this[]",
                    _ => "?",
                };
                return TypePath(node) + ownerName + "." + accessor.Keyword.Text;
            case LocalFunctionStatementSyntax local:
                for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
                {
                    if (BodyOf(ancestor) is not null)
                    {
                        return LabelOf(ancestor) + "." + local.Identifier.Text;
                    }
                }

                return TypePath(node) + local.Identifier.Text;
            default:
                return "?";
        }
    }

    private static string TypePath(SyntaxNode node)
    {
        var names = new List<string>();
        for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is BaseTypeDeclarationSyntax type && type.Identifier.Text.Length > 0)
            {
                names.Insert(0, type.Identifier.Text);
            }
        }

        return names.Count == 0 ? "" : string.Join('.', names) + ".";
    }
}
