namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The nodes of a member that may change a variable after its declaration. <paramref name="IsUnknown"/> is set when the
/// member of the variable is not known, or when a reference to the variable leaves the places that the analysis follows
/// (its address, a call that returns a reference into it), which counts as changed.
/// </summary>
internal readonly record struct VariableChanges(bool IsUnknown, ImmutableArray<SyntaxNode> Nodes)
{
    /// <summary>Whether the variable may change at all.</summary>
    public bool Any => IsUnknown || !Nodes.IsDefaultOrEmpty;
}
