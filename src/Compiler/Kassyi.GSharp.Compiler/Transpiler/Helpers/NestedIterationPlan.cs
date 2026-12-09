namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>Writes the body that <see cref="NestedIterationPlan.WriteWithPlan{TState}"/> sets the plan up for.</summary>
internal delegate void WriteBody<TState>(ref TranspileContext context, TState state);

/// <summary>
/// Makes the iteration plan of the body of a local function or a lambda written in a CUDA kernel or device function, so
/// that a loop in it keeps the lanes of its own iterations apart for <c>Warp.ActiveMask()</c> as a loop of the method
/// body does (<see cref="ActiveMaskIterationPlanner"/>). A body that runs in place (the body of a <c>Gpu.ForUnroll</c> or
/// the like) is also written under the keys of the loops that hold the macro call (<see cref="Emitter.ActiveMaskPrefixKeys"/>).
/// </summary>
internal static class NestedIterationPlan
{
    /// <summary>
    /// Gets the plan of <paramref name="block"/>, a body written inside the method being emitted, and whether there is
    /// one. There is none on the CPU paths (which use no keys) and for a body of another tree (a struct member, a sort
    /// comparison), which keep the plan of the method being emitted.
    /// </summary>
    public static bool TryPlan(
        BlockSyntax block,
        ref TranspileContext context,
        [NotNullWhen(true)] out ActiveMaskIterationPlan? plan)
    {
        // The emitter is a struct: a copy would lose the plans that are kept for the next emission of the same body
        ref var emitter = ref context.Emitter;
        if (!emitter.Dialect.IsCuda || emitter.ActiveMaskScope is not { } scope || !scope.Contains(block))
        {
            plan = null;
            return false;
        }

        emitter.NestedIterationPlans ??= [];
        // A plan is numbered from the counter where its body was first emitted; a body emitted again from another counter
        // gets a new plan
        if (emitter.NestedIterationPlans.TryGetValue(block, out plan) &&
            plan.FirstCounter == emitter.NextIterationCounter)
        {
            return true;
        }

        plan = ActiveMaskIterationPlanner.Plan(
            block,
            scope,
            context.Query.SemanticModel,
            emitter.Dialect,
            emitter.NextIterationCounter,
            isNested: true);
        emitter.NestedIterationPlans[block] = plan;
        return true;
    }

    /// <summary>
    /// The prefix keys for the body of <paramref name="macroCall"/>: the keys that already hold the code being emitted,
    /// then the keys of the loops of the current plan that hold the call. A body written in place is read where the macro
    /// is, so the loops around the macro are loops around every read of the mask in the body.
    /// </summary>
    public static ImmutableArray<IterationKey> PrefixOfMacroBody(
        InvocationExpressionSyntax macroCall,
        ref TranspileContext context)
    {
        var prefix = context.Emitter.ActiveMaskPrefixKeys;
        return context.Emitter.ActiveMaskIterations is { } outer &&
               outer.TryGetKeys(macroCall, out var keys) &&
               !keys.IsDefaultOrEmpty
            ? prefix.AddRange(keys)
            : prefix;
    }

    /// <summary>
    /// Writes <paramref name="body"/> with <paramref name="write"/> under <paramref name="prefix"/> and, when
    /// <paramref name="body"/> is a block that has a plan (<see cref="TryPlan"/>), under the plan of its own: the counters
    /// of the plan are declared in a block around the body. The plan, the prefix and the counter numbering of the method
    /// come back when the body ends, so the body that follows starts from the same state.
    /// </summary>
    public static void WriteWithPlan<TState>(
        SyntaxNode? body,
        ImmutableArray<IterationKey> prefix,
        ref TranspileContext context,
        TState state,
        WriteBody<TState> write)
    {
        var previousIterations = context.Emitter.ActiveMaskIterations;
        var previousNextCounter = context.Emitter.NextIterationCounter;
        var previousPrefix = context.Emitter.ActiveMaskPrefixKeys;
        context.Emitter.ActiveMaskPrefixKeys = prefix;
        ActiveMaskIterationPlan? nested = null;
        if (body is BlockSyntax block && TryPlan(block, ref context, out var planned))
        {
            nested = planned;
            context.Emitter.ActiveMaskIterations = nested;
            if (nested.CounterCount > 0)
            {
                context.Emitter.NextIterationCounter = nested.FirstCounter + nested.CounterCount;
            }
        }

        try
        {
            if (nested is { CounterCount: > 0 })
            {
                using (context.Emitter.Writer.Scope())
                {
                    ActiveMaskIterationEmitter.EmitDeclarations(nested, ref context);
                    write(ref context, state);
                }
            }
            else
            {
                write(ref context, state);
            }
        }
        finally
        {
            context.Emitter.ActiveMaskIterations = previousIterations;
            context.Emitter.NextIterationCounter = previousNextCounter;
            context.Emitter.ActiveMaskPrefixKeys = previousPrefix;
        }
    }
}
