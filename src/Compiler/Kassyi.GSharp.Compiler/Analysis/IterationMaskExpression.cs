namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// What the CUDA text of one call needs to name the lanes of its own iteration: the loop keys that narrow
/// <c>__activemask()</c>, and whether the code also narrows to the iteration mask it was given. The plan of
/// <c>Warp.ActiveMask()</c> itself and of the argument that a call passes to a callee with the hidden iteration mask
/// (<see cref="IterationMaskParameters"/>).
/// </summary>
/// <param name="Keys">The keys of the loops that hold the call, outermost first; empty outside such loops.</param>
/// <param name="UsesOwnMask">
/// Whether the code that holds the call has an iteration mask of its own to narrow to (a device function or local
/// function that takes one); a kernel and a struct member have none.
/// </param>
internal readonly record struct IterationMaskExpression(ImmutableArray<IterationKey> Keys, bool UsesOwnMask)
{
    /// <summary>
    /// The expression of <paramref name="call"/> under <paramref name="plan"/>, after the keys of
    /// <paramref name="prefix"/>: the loops around the macro whose body holds the call.
    /// </summary>
    public static IterationMaskExpression For(
        InvocationExpressionSyntax call,
        ActiveMaskIterationPlan? plan,
        bool ownMaskInScope,
        ImmutableArray<IterationKey> prefix)
    {
        var keys = prefix.IsDefault ? ImmutableArray<IterationKey>.Empty : prefix;
        if (plan != null && plan.TryGetKeys(call, out var planned) && !planned.IsDefaultOrEmpty)
        {
            keys = keys.IsEmpty ? planned : keys.AddRange(planned);
        }

        return new IterationMaskExpression(keys, ownMaskInScope);
    }

    /// <summary>
    /// Whether <c>Warp.ActiveMask()</c> keeps its plain <c>__activemask()</c> text: no loop key and no mask of its own.
    /// </summary>
    public bool IsPlainActiveMask => Keys.IsEmpty && !UsesOwnMask;

    /// <summary>
    /// Whether the argument for a callee is a constant or the mask of the caller as it is: no loop key to narrow to.
    /// </summary>
    public bool PassesOwnMaskUnchanged => Keys.IsEmpty;
}
