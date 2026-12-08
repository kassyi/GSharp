namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Makes the iteration plan of the body of a local function or a lambda written in a CUDA kernel or device function, so
/// that a loop in it keeps the lanes of its own iterations apart for <c>Warp.ActiveMask()</c> as a loop of the method
/// body does (<see cref="ActiveMaskIterationPlanner"/>).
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
}
