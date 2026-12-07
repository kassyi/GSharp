using System.Diagnostics;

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
        var emitter = context.Emitter;
        if (!emitter.Dialect.IsCuda || emitter.ActiveMaskScope is not { } scope || !scope.Contains(block))
        {
            plan = null;
            return false;
        }

        emitter.NestedIterationPlans ??= [];
        if (emitter.NestedIterationPlans.TryGetValue(block, out plan))
        {
            Debug.Assert(plan.FirstCounter == emitter.NextIterationCounter, "A body is emitted again from the same counter.");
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
