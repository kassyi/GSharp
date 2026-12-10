using Kassyi.GSharp.Compiler.Backends.Managed.Support;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;

namespace Kassyi.GSharp.Compiler.Backends.Managed;

/// <summary>
/// Lowering of an <see cref="IrBodyFront"/> for the managed route: evaluates the scan under the split policy of the
/// profile, runs <see cref="IrDecisions"/>, verifies invariants, and checks <see cref="IrManagedSupport"/>. The body
/// is not sequenced.
/// </summary>
internal static class IrManagedBodyLowering
{
    /// <summary>
    /// The IR body of <paramref name="front"/> for the managed route, or why it has none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The decided body breaks an invariant.</exception>
    public static IrManagedBodyResult TryLower(IrBodyFront front, ManagedBodyProfile profile,
        CancellationToken cancellationToken)
    {
        if (IrBodyStages.TryDecide(front, profile.Splits, profile.DecisionDialect, IrDecisions.Decide,
                out var reason, out var detail) is not { } decidedBody)
        {
            return IrManagedBodyResult.Ineligible(reason, detail);
        }

        ImmutableArray<IrSupportKey> unsupported;
        using (IrBodyProbe.Measure(IrBodyStage.Support))
        {
            unsupported = IrManagedSupport.Check(decidedBody.Decided, profile);
        }

        return unsupported.IsEmpty
            ? IrManagedBodyResult.Eligible(
                new IrManagedBody(front, profile, decidedBody.Decided, decidedBody.Decisions))
            : new IrManagedBodyResult(null, IrBodyIneligibility.UnsupportedForm, unsupported[0].ToString(),
                unsupported);
    }
}
