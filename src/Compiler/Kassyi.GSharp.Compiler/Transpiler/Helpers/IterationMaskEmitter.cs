namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the CUDA text of the hidden iteration mask: the last parameter of a device function or local function that
/// reaches <c>Warp.ActiveMask()</c>, the argument of a call to one, and <c>Warp.ActiveMask()</c> narrowed to the lanes
/// of the iteration (<see cref="IterationMaskExpression"/>).
/// </summary>
/// <remarks>
/// The decisions are made in <see cref="IterationMaskParameters"/> and <see cref="ActiveMaskIterationPlanner"/>; this
/// class only writes. A kernel passes <c>0xFFFFFFFFu</c> where it has no loop key: its own mask is every lane.
/// </remarks>
internal static class IterationMaskEmitter
{
    // The mask of every lane, for a call that sits in a kernel (or a struct member) outside any keyed loop
    private const string AllLanes = "0xFFFFFFFFu";

    /// <summary>The GSH0003 text for a method that takes the iteration mask, named without being called.</summary>
    public const string PassedAsDelegate =
        "method group of a device function that reaches Warp.ActiveMask(): the hidden iteration mask parameter " +
        "cannot be passed through a delegate";

    /// <summary>The GSH0003 text for a call that G# writes without a call in the source, of a callee with the mask.</summary>
    public const string ImplicitCall =
        "call of a device function that reaches Warp.ActiveMask() from a form without a call expression: the " +
        "hidden iteration mask parameter cannot be passed";

    /// <summary>
    /// Whether <paramref name="method"/> takes the hidden iteration mask for the dialect of <paramref name="context"/>.
    /// </summary>
    public static bool Takes(IMethodSymbol method, ref TranspileContext context) =>
        IterationMaskParameters.Takes(method, context.Emitter.Dialect, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Appends <c>unsigned int __gsharp_iteration_mask</c>, the hidden last parameter, after a comma when
    /// <paramref name="hasPrecedingParameters"/>.
    /// </summary>
    public static void AppendParameter(bool hasPrecedingParameters, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendIf(hasPrecedingParameters, ", ");
        context.Emitter.Writer.Append($"unsigned int {GSharpInternalNames.Lowering.IterationMask}");
    }

    /// <summary>
    /// Appends the parameter list of a local function that takes the iteration mask: its parameters, then
    /// <c>unsigned int __gsharp_iteration_mask</c>.
    /// </summary>
    public static void AppendParameterList(ParameterListSyntax parameters, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            for (var i = 0; i < parameters.Parameters.Count; i++)
            {
                context.Emitter.Writer.AppendIf(i > 0, ", ");
                context.Visitor.Visit(parameters.Parameters[i]);
            }

            AppendParameter(parameters.Parameters.Count > 0, ref context);
        }
    }

    /// <summary>
    /// Appends the last argument of a call to <paramref name="callee"/> when the callee takes the iteration mask, after a
    /// comma when <paramref name="hasPrecedingOperands"/>.
    /// </summary>
    public static void AppendArgument(InvocationExpressionSyntax call, IMethodSymbol callee,
        bool hasPrecedingOperands, ref TranspileContext context)
    {
        if (!Takes(callee, ref context))
        {
            return;
        }

        var expression = IterationMaskExpression.For(call, context.Emitter.ActiveMaskIterations,
            context.Emitter.IterationMaskInScope);
        context.Emitter.Writer.AppendIf(hasPrecedingOperands, ",");
        if (expression.PassesOwnMaskUnchanged)
        {
            context.Emitter.Writer.Append(expression.UsesOwnMask ? GSharpInternalNames.Lowering.IterationMask : AllLanes);
            return;
        }

        AppendLanes(in expression, ref context);
    }

    /// <summary>
    /// Appends <c>Warp.ActiveMask()</c> as the text of <paramref name="expression"/>: the lanes that are active together
    /// and in the same iteration of the loops that hold the call, and of the iteration mask of the function.
    /// </summary>
    public static void AppendActiveMask(in IterationMaskExpression expression, ref TranspileContext context) =>
        AppendLanes(in expression, ref context);

    /// <summary>
    /// Records a failure (GSH0003) when <paramref name="reference"/> names <paramref name="method"/> without calling it
    /// (a method group) and the method takes the iteration mask: the hidden argument cannot be passed through a
    /// delegate.
    /// </summary>
    public static void FailIfReferencedWithoutCall(ExpressionSyntax reference, IMethodSymbol method,
        ref TranspileContext context)
    {
        if (!CallTargetClassifier.IsCalledReference(reference) && Takes(method, ref context))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, reference, PassedAsDelegate);
        }
    }

    // [(]<keys around __activemask()>[&__gsharp_iteration_mask)]
    private static void AppendLanes(in IterationMaskExpression expression, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.AppendIf(expression.UsesOwnMask, "(");
        AppendKeyed(expression.Keys, expression.Keys.Length - 1, ref context);
        writer.AppendIf(expression.UsesOwnMask, $"&{GSharpInternalNames.Lowering.IterationMask})");
    }

    private static void AppendKeyed(ImmutableArray<IterationKey> keys, int index, ref TranspileContext context)
    {
        if (index < 0)
        {
            context.Emitter.Writer.Append("__activemask()");
            return;
        }

        context.Emitter.Writer.Append("__match_any_sync");
        using (context.Emitter.Writer.Parentheses())
        {
            AppendKeyed(keys, index - 1, ref context);
            context.Emitter.Writer.Append(',');
            AppendKey(keys[index], ref context);
        }
    }

    private static void AppendKey(IterationKey key, ref TranspileContext context)
    {
        if (key.Kind == IterationKeyKind.LoopVariable && key.LoopVariable is { } loopVariable)
        {
            context.Emitter.Writer.Append("(unsigned int)");
            CppNameResolver.AppendSymbolName(loopVariable, ref context);
            return;
        }

        context.Emitter.Writer.Append($"{GSharpInternalNames.Lowering.IterationCounterPrefix}{key.CounterIndex}");
    }
}
