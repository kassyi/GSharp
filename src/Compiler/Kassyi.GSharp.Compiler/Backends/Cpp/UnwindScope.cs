namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// The guards of the <c>using</c> scopes that a failed check leaves, as the C++ block of the check sees them: the view
/// of the trap call (<see cref="Transpiler.Helpers.UnwindingTrap"/>). Empty on the CPU
/// dialects and outside every <c>using</c>.
/// </summary>
/// <param name="guards">The guards in scope, the innermost last.</param>
internal readonly struct UnwindScope(IReadOnlyList<string>? guards)
{
    /// <summary>The scope of a check with no guard to dispose.</summary>
    public static UnwindScope None => default;

    /// <summary>The number of guards a failed check disposes.</summary>
    public int Count => guards is null ? 0 : guards.Count;

    /// <summary>Whether a failed check disposes nothing.</summary>
    public bool IsEmpty => Count == 0;

    /// <summary>Writes <c>, &lt;guard&gt;</c> for each guard, the innermost first, as C# disposes while the exception leaves.</summary>
    public void AppendGuards(SourceWriter writer)
    {
        if (guards is null)
        {
            return;
        }

        for (var i = guards.Count - 1; i >= 0; i--)
        {
            writer.Append($", {guards[i]}");
        }
    }
}
