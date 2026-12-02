#nullable enable
using Kassyi.GSharp.Compiler.Backends;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// What <see cref="IrCppSpellingComparer"/> found for one method or, after <see cref="Add"/>, for many: for each key of
/// the expressions the C++ writer spells, how many it compared with the syntax route and how many were the same
/// text, how many the syntax route could not spell at all, and the first differences.
/// </summary>
internal sealed class IrSpellingReport
{
    /// <summary>The differences that are kept; the counts go on after it.</summary>
    public const int MaxMismatches = 50;

    private readonly Dictionary<IrSupportKey, int> _compared = [];
    private readonly Dictionary<IrSupportKey, int> _matched = [];
    private readonly Dictionary<IrSupportKey, int> _legacyFailures = [];
    private readonly Dictionary<IrSupportKey, int> _unobservable = [];
    private readonly List<IrSpellingMismatch> _mismatches = [];

    /// <summary>The keys that were compared, ordered by their text.</summary>
    public IEnumerable<IrSupportKey> Keys =>
        _compared.Keys
            .Union(_legacyFailures.Keys)
            .Union(_unobservable.Keys)
            .OrderBy(static key => key.ToString(), StringComparer.Ordinal);

    /// <summary>The first differences, up to <see cref="MaxMismatches"/>.</summary>
    public IReadOnlyList<IrSpellingMismatch> Mismatches => _mismatches;

    /// <summary>How many expressions of <paramref name="key"/> the writers spelled both ways.</summary>
    public int Compared(IrSupportKey key) => _compared.GetValueOrDefault(key);

    /// <summary>How many of them gave the same text.</summary>
    public int Matched(IrSupportKey key) => _matched.GetValueOrDefault(key);

    /// <summary>How many expressions of <paramref name="key"/> the syntax route threw on (not compared).</summary>
    public int LegacyFailures(IrSupportKey key) => _legacyFailures.GetValueOrDefault(key);

    /// <summary>
    /// Records one expression whose two spellings were <paramref name="legacy"/> and <paramref name="ir"/>.
    /// </summary>
    public void AddComparison(IrSupportKey key, string legacy, string ir, string method)
    {
        _compared[key] = Compared(key) + 1;
        if (string.Equals(legacy, ir, StringComparison.Ordinal))
        {
            _matched[key] = Matched(key) + 1;
        }
        else if (_mismatches.Count < MaxMismatches)
        {
            _mismatches.Add(new IrSpellingMismatch(key, legacy, ir, method));
        }
    }

    /// <summary>
    /// How many expressions of <paramref name="key"/> have no text of their own in the syntax route (not compared).
    /// </summary>
    public int Unobservable(IrSupportKey key) => _unobservable.GetValueOrDefault(key);

    /// <summary>Records one expression whose text the syntax route does not write apart from its context.</summary>
    public void AddUnobservable(IrSupportKey key) => _unobservable[key] = Unobservable(key) + 1;

    /// <summary>Records one expression that the syntax route threw on.</summary>
    public void AddLegacyFailure(IrSupportKey key) => _legacyFailures[key] = LegacyFailures(key) + 1;

    /// <summary>Adds the counts and the differences of <paramref name="other"/>.</summary>
    public void Add(IrSpellingReport other)
    {
        foreach (var (key, count) in other._compared)
        {
            _compared[key] = Compared(key) + count;
        }

        foreach (var (key, count) in other._matched)
        {
            _matched[key] = Matched(key) + count;
        }

        foreach (var (key, count) in other._legacyFailures)
        {
            _legacyFailures[key] = LegacyFailures(key) + count;
        }

        foreach (var (key, count) in other._unobservable)
        {
            _unobservable[key] = Unobservable(key) + count;
        }

        _mismatches.AddRange(other._mismatches.Take(MaxMismatches - _mismatches.Count));
    }
}

/// <summary>An expression the two routes spelled as different text.</summary>
/// <param name="Key">The key of the expression.</param>
/// <param name="Legacy">The text of the syntax route.</param>
/// <param name="Ir">The text of the IR writer.</param>
/// <param name="Method">The method it is in.</param>
internal sealed record IrSpellingMismatch(IrSupportKey Key, string Legacy, string Ir, string Method);
