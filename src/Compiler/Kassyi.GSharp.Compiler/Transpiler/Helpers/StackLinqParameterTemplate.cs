namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the template header of a device function: one type parameter for each StackLinq query (and on CUDA each delegate) it takes
/// (<see cref="StackLinqParameterTypes"/>), followed by the hidden parameter the function needs (<c>TDsmem</c> for the
/// table of dynamic shared memory, <c>TRoot</c> for the root of a state machine), in one
/// <c>template &lt;...&gt;</c>. A function that needs none writes nothing.
/// </summary>
internal static class StackLinqParameterTemplate
{
    /// <summary>
    /// Writes <c>template &lt;typename __gsharp_tq_0, ..., typename &lt;hiddenTypeParameter&gt;&gt; </c> for
    /// <paramref name="method"/>, or nothing when there is no type parameter to write.
    /// </summary>
    /// <param name="method">The device function, or <see langword="null"/> when it has no symbol.</param>
    /// <param name="hiddenTypeParameter">The type parameter of the hidden parameter, or <see langword="null"/> for none.</param>
    /// <param name="context">The transpile context.</param>
    public static void AppendHeader(IMethodSymbol? method, string? hiddenTypeParameter, ref TranspileContext context)
    {
        var names = method is null ? ImmutableArray<string>.Empty : StackLinqParameterTypes.GetTypeParameterNames(method, context.Emitter.Dialect);
        if (names.IsEmpty && hiddenTypeParameter is null)
        {
            return;
        }

        var writer = context.Emitter.Writer;
        writer.Append("template <");
        var written = false;
        foreach (var name in names)
        {
            writer.AppendIf(written, ", ");
            writer.Append($"typename {name}");
            written = true;
        }

        if (hiddenTypeParameter is not null)
        {
            writer.AppendIf(written, ", ");
            writer.Append($"typename {hiddenTypeParameter}");
        }

        writer.Append("> ");
    }
}
