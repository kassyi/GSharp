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

        var enclosing = BeginCallable(callable, body, ref context, out var plan);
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

        var enclosing = BeginCallable(callable, body, ref context, out var plan);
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

    /// <summary>
    /// Makes the plan of <paramref name="callable"/> (whose block is <paramref name="body"/>) the current one and returns
    /// the plan that was current, for <see cref="EndCallable"/>. The caller declares the counters of
    /// <paramref name="plan"/> at the start of the body it emits.
    /// </summary>
    public static ActiveMaskIterationPlan? BeginCallable(
        SyntaxNode callable,
        BlockSyntax body,
        ref TranspileContext context,
        out ActiveMaskIterationPlan plan)
    {
        var enclosing = context.Emitter.ActiveMaskIterations;
        plan = ActiveMaskIterationPlanner.Plan(
            callable,
            body,
            context.Query.SemanticModel,
            isDeviceFunction: false,
            context.Emitter.Dialect);
        context.Emitter.ActiveMaskIterations = plan;
        return enclosing;
    }

    /// <summary>Makes <paramref name="enclosing"/>, the result of <see cref="BeginCallable"/>, the current plan again.</summary>
    public static void EndCallable(ActiveMaskIterationPlan? enclosing, ref TranspileContext context) =>
        context.Emitter.ActiveMaskIterations = enclosing;

    public static void EmitDeclarations(ActiveMaskIterationPlan plan, ref TranspileContext context)
    {
        for (var i = 0; i < plan.CounterCount; i++)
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
