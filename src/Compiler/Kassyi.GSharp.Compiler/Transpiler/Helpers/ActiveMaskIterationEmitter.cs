namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// Emits CUDA per-iteration counter declarations, resets, and increments planned by
/// <see cref="ActiveMaskIterationPlan"/>.
/// </summary>
internal static class ActiveMaskIterationEmitter
{
    /// <summary>
    /// Visits <paramref name="body"/>, the block of a local function or lambda, under a plan of its own: the counters of
    /// its loops are declared at the start of the block, and the keys, resets and increments of its statements come from
    /// that plan. The plan of the enclosing callable is current again afterwards. A block of any other owner is visited
    /// as it is.
    /// </summary>
    /// <remarks>
    /// [WHY] A loop of a nested callable is run by the activation of that callable, not by the one of the method that
    /// holds it, so its counters belong to the callable. The plan is made here, on the block that is emitted, so that
    /// what is looked up is what was planned (an emitted copy of the body included).
    /// </remarks>
    public static void VisitCallableBody(BlockSyntax body, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            body.Parent is not { } callable ||
            !ActiveMaskIterationPlanner.IsNestedCallable(callable))
        {
            context.Visitor.VisitStatementOrBlock(body);
            return;
        }

        var enclosing = BeginCallable(callable, body, ref context, inPlace: false, out var plan);
        try
        {
            if (plan.CounterCount == 0)
            {
                context.Visitor.VisitStatementOrBlock(body);
                return;
            }

            using (context.Emitter.Writer.Scope())
            {
                EmitDeclarations(plan, ref context);
                context.Visitor.VisitStatementOrBlock(body);
            }
        }
        finally
        {
            EndCallable(enclosing, ref context);
        }
    }

    /// <summary>
    /// Visits <paramref name="body"/>, the block of the lambda of a macro that emits its body inline (<c>Gpu.ForUnroll</c>,
    /// <c>Gpu.GridStrideLoop</c>, <c>Gpu.SingleThread</c>), under a plan of its own, with the counters declared in the scope
    /// the caller opened. A body of any other owner, or on another dialect, is visited as it is.
    /// </summary>
    /// <remarks>
    /// [WHY] The body is a lambda, which the plan of the method that holds it skips, so without this its loops are never
    /// keyed. A body that a macro emits several times (an unrolled loop) is planned for each copy: the copies are the
    /// same nodes, so every copy gets the same plan in a scope of its own.
    /// </remarks>
    public static void VisitMacroBody(BlockSyntax body, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            body.Parent is not { } callable ||
            !ActiveMaskIterationPlanner.IsNestedCallable(callable))
        {
            context.Visitor.Visit(body);
            return;
        }

        var enclosing = BeginCallable(callable, body, ref context, inPlace: true, out var plan);
        try
        {
            EmitDeclarations(plan, ref context);
            context.Visitor.Visit(body);
        }
        finally
        {
            EndCallable(enclosing, ref context);
        }
    }

    /// <summary>The plan and the keys of the loops around a body that <see cref="BeginCallable"/> made current.</summary>
    public readonly record struct EnclosingPlan(ActiveMaskIterationPlan? Plan, ImmutableArray<IterationKey> PrefixKeys);

    /// <summary>
    /// Makes the plan of <paramref name="callable"/> (whose block is <paramref name="body"/>) the current one and returns
    /// what was current, for <see cref="EndCallable"/>. The caller declares the counters of <paramref name="plan"/> at the
    /// start of the body it emits.
    /// </summary>
    /// <param name="callable">The local function or lambda whose body is written.</param>
    /// <param name="body">The block of <paramref name="callable"/>.</param>
    /// <param name="context">The transpile context.</param>
    /// <param name="inPlace">
    /// Whether the body is written where the macro that holds it is called (the body of a <c>Gpu.ForUnroll</c> or the
    /// like): a read of the mask in it is keyed by the loops around the macro call, first, and its counters are numbered
    /// on from those around it. Any other body runs where it is called, and keys its loops from counter 0.
    /// </param>
    /// <param name="plan">The plan of the body.</param>
    public static EnclosingPlan BeginCallable(
        SyntaxNode callable,
        BlockSyntax body,
        ref TranspileContext context,
        bool inPlace,
        out ActiveMaskIterationPlan plan)
    {
        var enclosing = new EnclosingPlan(context.Emitter.ActiveMaskIterations, context.Emitter.ActiveMaskPrefixKeys);
        var model = context.Query.SemanticModel;
        var prefix = ImmutableArray<IterationKey>.Empty;
        var firstCounter = 0;
        if (inPlace)
        {
            prefix = PrefixOfMacroBody(callable, in enclosing);
            firstCounter = enclosing.Plan is { } outer ? outer.FirstCounter + outer.CounterCount : 0;
        }

        // [WHY] A callable that a rewrite copied (a statement of a Gpu.SyncGrid body that holds a return, and the
        // Gpu.SyncGrid body inside it, which is copied again for its own returns) is a tree outside the compilation. The
        // plan is made on the node of the user's source that the copy keeps the span of, so that every copy finds its
        // loops, calls and labels by that span (ActiveMaskIterationPlan.TryGetPlanned), however often it was copied
        if (!model.TryGetOriginalNode(callable, out var original, out var originalModel) ||
            ReferenceEquals(original, callable) ||
            original.RawKind != callable.RawKind ||
            GetBlock(original) is not { } originalBody)
        {
            original = callable;
            originalBody = body;
            originalModel = model;
        }

        plan = ActiveMaskIterationPlanner.Plan(
            original,
            originalBody,
            originalModel,
            isDeviceFunction: false,
            context.Emitter.Dialect,
            firstCounter);
        context.Emitter.ActiveMaskIterations = plan;
        context.Emitter.ActiveMaskPrefixKeys = prefix;
        return enclosing;
    }

    // The keys of the loops around the macro whose body is the lambda: those around the macro that holds it, then the loops of
    // the current plan that hold the call
    private static ImmutableArray<IterationKey> PrefixOfMacroBody(SyntaxNode lambda, in EnclosingPlan enclosing) =>
        enclosing.Plan is { } outer &&
        lambda.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax macroCall } } &&
        outer.TryGetKeys(macroCall, out var macroKeys) &&
        !macroKeys.IsDefaultOrEmpty
            ? enclosing.PrefixKeys.AddRange(macroKeys)
            : enclosing.PrefixKeys;

    /// <summary>
    /// Visits <paramref name="body"/>, the expression of the lambda of a macro that emits its body inline, under the keys of
    /// the loops around the macro call: an expression holds no loop, so it has no plan of its own.
    /// </summary>
    public static void VisitMacroExpressionBody(ExpressionSyntax body, ref TranspileContext context)
    {
        var enclosing = BeginExpressionBody(body, ref context);
        try
        {
            context.Visitor.Visit(body);
        }
        finally
        {
            EndCallable(enclosing, ref context);
        }
    }

    /// <summary>
    /// Makes the keys of the loops around the macro call that holds <paramref name="body"/>, the expression of its lambda,
    /// the keys of the reads of the mask in it. The plan stays the current one: an expression holds no loop. The caller
    /// ends it with <see cref="EndCallable"/>.
    /// </summary>
    public static EnclosingPlan BeginExpressionBody(ExpressionSyntax body, ref TranspileContext context)
    {
        var enclosing = new EnclosingPlan(context.Emitter.ActiveMaskIterations, context.Emitter.ActiveMaskPrefixKeys);
        if (context.Emitter.Dialect.IsCuda && body.Parent is { } callable)
        {
            context.Emitter.ActiveMaskPrefixKeys = PrefixOfMacroBody(callable, in enclosing);
        }

        return enclosing;
    }

    private static BlockSyntax? GetBlock(SyntaxNode callable) => callable switch
    {
        AnonymousFunctionExpressionSyntax function => function.Body as BlockSyntax,
        LocalFunctionStatementSyntax localFunction => localFunction.Body,
        _ => null
    };

    /// <summary>Makes <paramref name="enclosing"/>, the result of <see cref="BeginCallable"/>, the current plan again.</summary>
    public static void EndCallable(EnclosingPlan enclosing, ref TranspileContext context)
    {
        context.Emitter.ActiveMaskIterations = enclosing.Plan;
        context.Emitter.ActiveMaskPrefixKeys = enclosing.PrefixKeys;
    }

    public static void EmitDeclarations(ActiveMaskIterationPlan plan, ref TranspileContext context)
    {
        for (var i = plan.FirstCounter; i < plan.FirstCounter + plan.CounterCount; i++)
        {
            context.Emitter.Writer.AppendLine(
                $"unsigned long long {GSharpInternalNames.Lowering.IterationCounterPrefix}{i} = 0ull;");
        }
    }

    public static void EmitResets(StatementSyntax statement, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Emitter.ActiveMaskIterations is not { } plan ||
            !plan.TryGetResetCounters(statement, out var counters))
        {
            return;
        }

        foreach (var counter in counters)
        {
            context.Emitter.Writer.AppendLine(
                $"{GSharpInternalNames.Lowering.IterationCounterPrefix}{counter}=0ull;");
        }
    }

    public static void EmitPostLabelResets(LabeledStatementSyntax label, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Emitter.ActiveMaskIterations is not { } plan ||
            !plan.TryGetPostLabelResetCounters(label, out var counters))
        {
            return;
        }

        foreach (var counter in counters)
        {
            context.Emitter.Writer.AppendLine(
                $"{GSharpInternalNames.Lowering.IterationCounterPrefix}{counter}=0ull;");
        }
    }

    public static void EmitSwitchResets(SwitchStatementSyntax switchStatement, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Emitter.ActiveMaskIterations is not { } plan ||
            !plan.TryGetSwitchResets(switchStatement, out var counters))
        {
            return;
        }

        foreach (var counter in counters)
        {
            context.Emitter.Writer.AppendLine(
                $"{GSharpInternalNames.Lowering.IterationCounterPrefix}{counter}=0ull;");
        }
    }

    public static void EmitLoopIncrement(StatementSyntax loop, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Emitter.ActiveMaskIterations is not { } plan ||
            !plan.TryGetLoopCounter(loop, out var counter))
        {
            return;
        }

        context.Emitter.Writer.AppendLine(
            $"++{GSharpInternalNames.Lowering.IterationCounterPrefix}{counter};");
    }

    public static void EmitLabelIncrement(LabeledStatementSyntax label, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Emitter.ActiveMaskIterations is not { } plan ||
            !plan.TryGetLabelCounters(label, out var counters))
        {
            return;
        }

        foreach (var counter in counters)
        {
            context.Emitter.Writer.AppendLine(
                $"++{GSharpInternalNames.Lowering.IterationCounterPrefix}{counter};");
        }
    }

    public static void EmitSwitchSectionIncrement(SwitchSectionSyntax section, ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda ||
            context.Emitter.ActiveMaskIterations is not { } plan ||
            !plan.TryGetSwitchSectionCounter(section, out var counter))
        {
            return;
        }

        context.Emitter.Writer.AppendLine(
            $"++{GSharpInternalNames.Lowering.IterationCounterPrefix}{counter};");
    }
}
