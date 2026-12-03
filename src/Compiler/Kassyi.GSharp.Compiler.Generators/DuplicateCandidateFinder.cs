#nullable enable
using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Picks, for the methods a pull request added, the existing methods that may be the same helper written again. A
/// person or a model then judges the few that remain. The rules keep out what cannot be a copy left behind: a method
/// the pull request moved, a candidate it merged, deleted or changed, and a pair where one calls the other.
/// </summary>
internal sealed class DuplicateCandidateFinder
{
    /// <summary>
    /// The fewest tokens an added body must have to be looked at: a getter or a one-line guard is written the same way
    /// by chance, and a copy of it costs little.
    /// </summary>
    public const int MinimumAddedTokens = 12;

    /// <summary>The share of all the words of two names that they must have in common to be close (the Jaccard index).</summary>
    public const double CloseNameShare = 0.5;

    /// <summary>The fewest words two close names must have in common.</summary>
    public const int CloseNameWords = 2;

    /// <summary>The most existing methods shown under one added method.</summary>
    public const int MaximumExisting = 4;

    // Words that start many unrelated names (IsX, TryX, GetX, ...): sharing one says nothing about the question asked.
    private static readonly HashSet<string> s_genericWords = new(StringComparer.Ordinal)
    {
        "Is", "Has", "Try", "Get", "To", "For", "Of", "The", "Can", "Should", "Write", "Emit", "Visit", "Add", "From",
        "In", "On", "At", "By", "With", "A", "An", "And", "Or", "Create", "Make", "Build", "Find", "Read", "Report",
    };

    private readonly Dictionary<string, List<MethodRecord>> _baseByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<MethodRecord>> _baseByShape = new(StringComparer.Ordinal);
    private readonly Func<string, string?> _readHead;
    private readonly Dictionary<string, ImmutableArray<MethodRecord>> _headMethods = new(StringComparer.Ordinal);

    /// <summary>Creates a finder over the methods of the files at the base.</summary>
    /// <param name="baseSources">The files of the compiler at the base of the pull request.</param>
    /// <param name="readHead">The text of a file at the head, or <c>null</c> when the file does not exist there.</param>
    public DuplicateCandidateFinder(IEnumerable<CloneSource> baseSources, Func<string, string?> readHead)
    {
        _readHead = readHead;
        foreach (var source in baseSources)
        {
            foreach (var method in MethodCatalog.Read(source.Path, source.Text))
            {
                Add(_baseByName, method.Name, method);
                if (method.Body.TokenCount >= CloneGroupIndex.MinimumTokens)
                {
                    Add(_baseByShape, method.Body.Shape, method);
                }
            }
        }
    }

    /// <summary>Gets the number of added methods that were looked at by the last <see cref="Find"/>.</summary>
    public int AddedCount { get; private set; }

    /// <summary>
    /// The candidates for the methods added in <paramref name="changed"/>; a method counts as added when the line of its
    /// signature is one of the added lines of its file.
    /// </summary>
    public ImmutableArray<DuplicateCandidate> Find(IEnumerable<ChangedSource> changed)
    {
        var added = new List<MethodRecord>();
        foreach (var file in changed)
        {
            var inFile = MethodCatalog.Read(file.Path, file.HeadText);
            foreach (var method in inFile)
            {
                if (file.AddedLines.Contains(method.Line) && !WasAlreadyThere(method) && !IsEditOfBaseMethod(method, inFile)
                    && method.Body.TokenCount >= MinimumAddedTokens)
                {
                    added.Add(method);
                }
            }
        }

        AddedCount = added.Count;
        var candidates = ImmutableArray.CreateBuilder<DuplicateCandidate>();
        foreach (var method in added)
        {
            var existing = ExistingFor(method);
            var sameChange = SameChangeFor(method, added);
            if (existing.Count > 0 || sameChange.Count > 0)
            {
                candidates.Add(new DuplicateCandidate(method, [.. existing], [.. sameChange]));
            }
        }

        // The order of the files is the order the caller listed them, which differs between systems: sort, so that the output is the same everywhere
        candidates.Sort(CompareCandidates);
        return candidates.ToImmutable();
    }

    /// <summary>
    /// Whether two names are close: they share at least <see cref="CloseNameWords"/> words, other than the generic
    /// ones, and the shared words are at least <see cref="CloseNameShare"/> of all the words of both.
    /// </summary>
    public static bool AreNamesClose(string left, string right)
    {
        if (left == right)
        {
            return true;
        }

        var leftWords = WordsOf(left);
        var rightWords = WordsOf(right);
        var shared = new HashSet<string>(leftWords, StringComparer.Ordinal);
        shared.IntersectWith(rightWords);
        var all = new HashSet<string>(leftWords, StringComparer.Ordinal);
        all.UnionWith(rightWords);
        return shared.Count >= CloseNameWords && (double)shared.Count / Math.Max(1, all.Count) >= CloseNameShare;
    }

    // A method at the base with the same name and body, in the same file or no longer at the head, was moved or edited
    // around its signature. One that is still at the head in another file means the added method is a copy of it.
    private bool WasAlreadyThere(MethodRecord method)
    {
        if (!_baseByName.TryGetValue(method.Name, out var sameName))
        {
            return false;
        }

        foreach (var old in sameName)
        {
            if (old.Body.Shape == method.Body.Shape && (old.Path == method.Path || !StillAtHead(old)))
            {
                return true;
            }
        }

        return false;
    }

    // A method that only forwards to one of the same name (a wrapper, or an overload that adds an argument) is a use of it, not a copy;
    // a forwarder under another name is compared like any other method
    private static bool IsSameNameForwarder(MethodRecord added, MethodRecord old) =>
        added.Name == old.Name && (added.Body.IsForwarder || old.Body.IsForwarder);

    // A method whose signature line changed but that has a base counterpart of its name in the same file (the file holds
    // no more methods of that name than before) was edited, not added: a renamed parameter, a changed return type.
    // A file with one more method of the name has a new overload instead.
    private bool IsEditOfBaseMethod(MethodRecord method, ImmutableArray<MethodRecord> inFile)
    {
        if (!_baseByName.TryGetValue(method.Name, out var sameName))
        {
            return false;
        }

        var free = new List<MethodRecord>();
        foreach (var old in sameName)
        {
            if (old.Path == method.Path)
            {
                free.Add(old);
            }
        }

        if (free.Count == 0)
        {
            return false;
        }

        var current = new List<MethodRecord>();
        foreach (var candidate in inFile)
        {
            if (candidate.Name == method.Name)
            {
                current.Add(candidate);
            }
        }

        // One to one: the methods of the name at the head take their partner at the base by the same signature first,
        // then by the same parameter types, then in source order. A method left without a partner is an added one.
        var matched = new bool[current.Count];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < current.Count; i++)
            {
                if (matched[i])
                {
                    continue;
                }

                var partner = free.FindIndex(old => pass switch
                {
                    0 => old.Signature == current[i].Signature,
                    1 => old.ParameterTypes == current[i].ParameterTypes,
                    _ => true,
                });
                if (partner >= 0)
                {
                    matched[i] = true;
                    free.RemoveAt(partner);
                }
            }
        }

        var self = current.FindIndex(candidate => candidate.Line == method.Line);
        return self >= 0 && matched[self];
    }

    private static int CompareCandidates(DuplicateCandidate left, DuplicateCandidate right)
    {
        var byPath = string.CompareOrdinal(left.Added.Path, right.Added.Path);
        if (byPath != 0)
        {
            return byPath;
        }

        var byName = string.CompareOrdinal(left.Added.Name, right.Added.Name);
        return byName != 0 ? byName : left.Added.Line.CompareTo(right.Added.Line);
    }

    // The other methods of the same change with the same body: a helper written twice in one pull request
    private static List<MethodRecord> SameChangeFor(MethodRecord method, List<MethodRecord> added)
    {
        var same = new List<MethodRecord>();
        if (method.Body.TokenCount < CloneGroupIndex.MinimumTokens)
        {
            return same;
        }

        foreach (var other in added)
        {
            // Two overloads of one name in one file are not copies of each other (the same rule as for an existing method)
            if (other.Body.Shape == method.Body.Shape && (other.Path != method.Path || other.Line != method.Line)
                && !(other.Path == method.Path && other.Name == method.Name) && !CallsEachOther(method, other))
            {
                same.Add(other);
            }
        }

        // The peers follow the order of the files too: sort them like the candidates
        same.Sort(static (left, right) =>
        {
            var byPath = string.CompareOrdinal(left.Path, right.Path);
            if (byPath != 0)
            {
                return byPath;
            }

            var byName = string.CompareOrdinal(left.Name, right.Name);
            return byName != 0 ? byName : left.Line.CompareTo(right.Line);
        });
        return same;
    }

    private List<MethodRecord> ExistingFor(MethodRecord added)
    {
        var picked = new List<MethodRecord>();
        if (added.Body.TokenCount >= CloneGroupIndex.MinimumTokens
            && _baseByShape.TryGetValue(added.Body.Shape, out var sameBody))
        {
            Consider(added, sameBody, picked);
        }

        var closeNames = new List<string>();
        foreach (var name in _baseByName.Keys)
        {
            if (AreNamesClose(added.Name, name))
            {
                closeNames.Add(name);
            }
        }

        closeNames.Sort(StringComparer.Ordinal);
        foreach (var name in closeNames)
        {
            Consider(added, _baseByName[name], picked);
        }

        return picked;
    }

    private void Consider(MethodRecord added, List<MethodRecord> pool, List<MethodRecord> picked)
    {
        foreach (var old in pool)
        {
            if (picked.Count >= MaximumExisting)
            {
                return;
            }

            // The base version of the file's own method of that name is the method itself, or an overload beside it
            if (old.Path == added.Path && old.Name == added.Name)
            {
                continue;
            }

            if (IsSameNameForwarder(added, old) || IsPicked(picked, old) || !StillAtHead(old) || CallsEachOther(added, old))
            {
                continue;
            }

            picked.Add(old);
        }
    }

    private static bool IsPicked(List<MethodRecord> picked, MethodRecord old)
    {
        foreach (var method in picked)
        {
            if (method.Path == old.Path && method.Line == old.Line)
            {
                return true;
            }
        }

        return false;
    }

    // A candidate the pull request merged, deleted or changed leaves no copy behind
    private bool StillAtHead(MethodRecord old)
    {
        if (!_headMethods.TryGetValue(old.Path, out var methods))
        {
            var text = _readHead(old.Path);
            methods = text is null ? [] : MethodCatalog.Read(old.Path, text);
            _headMethods.Add(old.Path, methods);
        }

        foreach (var method in methods)
        {
            if (method.Name == old.Name && method.Body.Shape == old.Body.Shape)
            {
                return true;
            }
        }

        return false;
    }

    // One of the two calls the other: a use, not a copy. Only the bodies are read, so the name in a signature is no call.
    // Two methods of one name are not compared this way: a call to that name is a recursion or an overload as often as it is the other method.
    private static bool CallsEachOther(MethodRecord added, MethodRecord old) =>
        added.Name != old.Name && (added.CalledNames.Contains(old.Name) || old.CalledNames.Contains(added.Name));

    private static HashSet<string> WordsOf(string name)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var i = 0;
        while (i < name.Length)
        {
            var start = i;
            if (name[i] is >= 'A' and <= 'Z')
            {
                i++;
                while (i < name.Length && (name[i] is >= 'a' and <= 'z' || name[i] is >= '0' and <= '9'))
                {
                    i++;
                }
            }
            else if (name[i] is >= 'a' and <= 'z')
            {
                while (i < name.Length && name[i] is >= 'a' and <= 'z')
                {
                    i++;
                }
            }
            else
            {
                i++;
                continue;
            }

            var word = name.AsSpan(start, i - start).ToString();
            if (!s_genericWords.Contains(word))
            {
                words.Add(word);
            }
        }

        return words;
    }

    private static void Add(Dictionary<string, List<MethodRecord>> map, string key, MethodRecord method)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map.Add(key, list);
        }

        list.Add(method);
    }
}
