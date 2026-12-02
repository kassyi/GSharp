#nullable enable
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Collects the methods, constructors, accessors and local functions of syntax trees whose bodies are the same after
/// <see cref="BodyNormalizer"/>: a helper copied from one file to another under new names. It parses nothing, so a
/// test host that already holds the trees of the compiler passes them in; <c>CloneGroupFinder</c> reads files.
/// </summary>
/// <remarks>
/// The groups are keyed by the SHA-256 hash of the normalized tokens (<see cref="ShapeHasher"/>), so the text of a body
/// is never kept: only the hash and the labels of its members are.
/// </remarks>
internal sealed class CloneGroupIndex
{
    /// <summary>
    /// The fewest tokens a normalized body must have to be compared. A guard or a getter below this size is written
    /// the same way by chance and costs nothing to write again; from this size on a body carries a decision worth
    /// keeping in one place.
    /// </summary>
    public const int MinimumTokens = 25;

    private static readonly string[] s_skippedFolders = ["obj", "bin", "StackLinqEmbedded"];

    private readonly Dictionary<string, List<string>> _labelsByShape = new(StringComparer.Ordinal);

    /// <summary>
    /// Adds the bodies of the tree <paramref name="root"/> of the file <paramref name="path"/>, the path relative to the
    /// scanned folder with <c>/</c> separators (see <see cref="TryGetLabelPath"/>).
    /// </summary>
    public void Add(string path, SyntaxNode root)
    {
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

            if (!_labelsByShape.TryGetValue(normalized.Shape, out var labels))
            {
                labels = [];
                _labelsByShape.Add(normalized.Shape, labels);
            }

            labels.Add(path + ":" + LabelOf(node));
        }
    }

    /// <summary>
    /// The groups of two or more bodies, each member written <c>path:Type.Member</c> (a local function
    /// <c>path:Type.Member.Local</c>, an accessor <c>path:Type.Property.get</c>, a constructor <c>path:Type.ctor</c>);
    /// members and groups are in ordinal order.
    /// </summary>
    public ImmutableArray<ImmutableArray<string>> ToGroups()
    {
        var groups = new List<ImmutableArray<string>>();
        foreach (var labels in _labelsByShape.Values)
        {
            if (labels.Count >= 2)
            {
                var sorted = new List<string>(labels);
                sorted.Sort(StringComparer.Ordinal);
                groups.Add([.. sorted]);
            }
        }

        groups.Sort(static (left, right) => string.CompareOrdinal(string.Join('\n', left), string.Join('\n', right)));
        return [.. groups];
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

    /// <summary>
    /// The label path of the file <paramref name="fullPath"/> under <paramref name="root"/>: relative, with <c>/</c>
    /// separators. False for a file the scan skips: outside the root (a linked shared file), in an <c>obj</c>,
    /// <c>bin</c> or <c>StackLinqEmbedded</c> folder, or generated (<c>*.g.cs</c>).
    /// </summary>
    public static bool TryGetLabelPath(string root, string fullPath, out string label)
    {
        label = "";
        var relative = Path.GetRelativePath(root, fullPath);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            || relative.EndsWith(".g.cs", StringComparison.Ordinal))
        {
            return false;
        }

        label = string.Create(relative.Length, relative, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = source[i] == '\\' ? '/' : source[i];
            }
        });
        var start = 0;
        for (var slash = label.IndexOf('/'); slash >= 0;
             slash = label.IndexOf('/', start))
        {
            if (Array.IndexOf(s_skippedFolders, label.AsSpan(start, slash - start).ToString()) >= 0)
            {
                return false;
            }

            start = slash + 1;
        }

        return true;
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
