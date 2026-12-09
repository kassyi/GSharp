namespace Kassyi.GSharp.Compiler.Transpiler.Rules.InvocationRules;

/// <summary>
/// Invocation transpiler rule that narrows a CUDA <c>Warp.ActiveMask()</c> call to the lanes of the same iteration: the
/// lanes of the keyed loops that hold it (<c>__match_any_sync</c>) and the iteration mask that its function was called
/// with (<see cref="IterationMaskParameters"/>).
/// </summary>
internal sealed class ActiveMaskTranspilerRule : IInvocationTranspilerRule
{
    public bool TryTranspile(InvocationExpressionSyntax node, ref TranspileContext context, IMethodSymbol symbol)
    {
        if (!context.Emitter.Dialect.IsCuda || !SyncIntrinsicClassifier.IsWarpActiveMask(symbol))
        {
            return false;
        }

        var expression = IterationMaskExpression.For(node, context.Emitter.ActiveMaskIterations,
            context.Emitter.IterationMaskInScope,
            context.Emitter.ActiveMaskPrefixKeys);
        if (expression.IsPlainActiveMask)
        {
            return false;
        }

        IterationMaskEmitter.AppendActiveMask(in expression, ref context);
        return true;
    }
}
