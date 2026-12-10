using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Sequencing;

namespace Kassyi.GSharp.Compiler.Backends;

/// <summary>The stages every backend route runs before its own support check.</summary>
internal static class IrBodyStages
{
    /// <summary>
    /// Evaluates the scan of <paramref name="front"/> under <paramref name="splits"/>, then decides the classified body
    /// with <paramref name="decide"/> and verifies the decided body. Returns <see langword="null"/> and the reason when
    /// the body takes no IR route.
    /// </summary>
    /// <exception cref="InvalidOperationException">The decided body breaks an invariant.</exception>
    public static IrDecidedBody? TryDecide(IrBodyFront front, IrSplitPolicy splits, ITranspilerDialect dialect,
        Func<IrMethod, IrDecisionContext, IrMethod> decide, out IrBodyIneligibility reason, out string detail)
    {
        if (front.Classified is not { } classified || front.Scan is not { } scan)
        {
            reason = IrBodyIneligibility.IrNotBuilt;
            detail = "";
            return null;
        }

        (reason, detail) = scan.Reason(splits);
        if (reason != IrBodyIneligibility.None)
        {
            return null;
        }

        var context = new IrDecisionContext(front.Compilation, IrTemporaryInitializers.Create(classified.Body),
            dialect, classified);
        IrMethod decided;
        using (IrBodyProbe.Measure(IrBodyStage.Decide))
        {
            decided = decide(classified, context);
            ThrowOnViolations("decided", IrDecisionInvariants.Verify(decided.Body, context.TemporaryInitializers));
        }

        return new IrDecidedBody(decided, context);
    }

    /// <summary>
    /// Sequences <paramref name="decided"/> and verifies the sequenced body.
    /// </summary>
    /// <exception cref="InvalidOperationException">The sequenced body breaks an invariant.</exception>
    public static IrMethod Sequence(IrMethod decided, IrDecisionContext decisions)
    {
        using (IrBodyProbe.Measure(IrBodyStage.Sequence))
        {
            var sequenced = IrSequencer.Sequence(decided, new IrSequenceContext(decisions));
            ThrowOnViolations("sequenced", IrSequenceInvariants.Verify(sequenced.Body));
            return sequenced;
        }
    }

    private static void ThrowOnViolations(string tree, ImmutableArray<string> violations)
    {
        if (!violations.IsEmpty)
        {
            throw new InvalidOperationException(
                $"The {tree} IR body breaks its invariants: {string.Join("; ", violations)}");
        }
    }
}
