namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// What the C++ closures of the lambdas and local functions of one member capture by value, and which captures G#
/// cannot make: the result of <see cref="LambdaCaptureEscapes.Analyze"/>.
/// </summary>
internal sealed class LambdaCapturePlanSet
{
    public static readonly LambdaCapturePlanSet Empty = new([], [], [], []);

    private readonly Dictionary<SyntaxNode, ImmutableArray<ISymbol>> _byValue;
    private readonly HashSet<SyntaxNode> _escaping;

    public LambdaCapturePlanSet(
        Dictionary<SyntaxNode, ImmutableArray<ISymbol>> byValue,
        HashSet<SyntaxNode> escaping,
        ImmutableArray<CaptureFinding> findings,
        ImmutableArray<CaptureCopy> copies)
    {
        _byValue = byValue;
        _escaping = escaping;
        Findings = findings;
        Copies = copies;
    }

    /// <summary>The captured variables that cannot be copied and outlive their scope (GSH0127).</summary>
    public ImmutableArray<CaptureFinding> Findings { get; }

    /// <summary>The captured variables that are copied, with the use that keeps their closure.</summary>
    public ImmutableArray<CaptureCopy> Copies { get; }

    /// <summary>
    /// The variables (and local functions) that the closure of <paramref name="function"/>, a node of the analyzed
    /// tree, captures by value.
    /// </summary>
    public ImmutableArray<ISymbol> GetByValue(SyntaxNode function) =>
        _byValue.TryGetValue(function, out var variables) ? variables : [];

    /// <summary>Whether the closure of <paramref name="function"/> is kept past a scope that holds C++ objects it
    /// refers to.</summary>
    public bool Escapes(SyntaxNode function) => _escaping.Contains(function);
}
