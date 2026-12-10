namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionInterceptors;

/// <summary>
/// Writes the temporary of a part of a target that a step or compound assignment evaluated first
/// (<see cref="IntegerSemanticsEmitter"/>, <see cref="TranspileContext"/> <c>Emitter.SpilledExpressions</c>).
/// </summary>
internal sealed class SpilledExpressionInterceptor : IExpressionInterceptor
{
    /// <inheritdoc />
    public bool TryAppend(ExpressionSyntax expression, ref TranspileContext context)
    {
        if (!TryGetSpilled(expression, in context, out var spilled))
        {
            return false;
        }

        EvaluationOrder.AppendTempName(context.Emitter.Writer, spilled);
        return true;
    }

    /// <summary>The number of the temporary that stands for <paramref name="expression"/>, when there is one.</summary>
    public static bool TryGetSpilled(ExpressionSyntax expression, in TranspileContext context, out int spilled)
    {
        var spilledExpressions = context.Emitter.SpilledExpressions;
        spilled = 0;
        return spilledExpressions.Count != 0 && spilledExpressions.TryGetValue(expression, out spilled);
    }
}
