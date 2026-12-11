namespace Kassyi.GSharp.Compiler.Ir.Sequencing;

/// <summary>
/// Whether operands interfere, by the rule the syntax path uses (<see cref="OperandEvaluationOrder.LastSpilledOperand"/>,
/// with <see cref="ExpressionEffects.InterferesWith"/>); the IR has no copy of the rule. <c>MustSequence</c> reads
/// <see cref="OperandEvaluationOrder.LastSequencedOperand"/>.
/// </summary>
internal static class IrSequenceGate
{
    /// <summary>Whether <paramref name="first"/> and the later <paramref name="second"/> interfere.</summary>
    public static bool Interferes(ExpressionEffects first, ExpressionEffects second) =>
        OperandEvaluationOrder.LastSpilledOperand([first, second]) >= 0;

    /// <summary>
    /// Whether <paramref name="first"/> and the later <paramref name="second"/> must be evaluated into temporaries: they
    /// interfere, or each runs a check the emitted C++ writes (<see cref="OperandEvaluationOrder.LastSequencedOperand"/>).
    /// </summary>
    public static bool MustSequence(ExpressionEffects first, ExpressionEffects second) =>
        OperandEvaluationOrder.LastSequencedOperand([first, second]) >= 0;
}
