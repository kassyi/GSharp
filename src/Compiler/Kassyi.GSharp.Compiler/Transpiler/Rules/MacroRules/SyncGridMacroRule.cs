namespace Kassyi.GSharp.Compiler.Transpiler.Rules.MacroRules;

/// <summary>
/// Transpiles a <c>Gpu.SyncGrid(body)</c> statement (CUDA): the statements of the body with a cooperative grid sync
/// (<c>__gsharp_grid_sync();</c>) between its top-level statements.
/// </summary>
/// <remarks>
/// <para>
/// The statements and the gaps that get a sync come from <see cref="SyncGridBody"/>, which the CPU lowering
/// (<see cref="PreLoweringExpander"/>) reads too, so both dialects synchronize at the same places. A nested block
/// (<c>for</c>, <c>if</c>, a loop macro body, a local function) is one statement and is emitted as usual, without syncs
/// inside it: a grid sync that only some threads reach deadlocks (#626). A <c>Gpu.SyncGrid(body)</c> written inside
/// such a block is a statement of its own and gets its own syncs.
/// </para>
/// <para>
/// A <c>Gpu.SyncGrid(body)</c> that is itself a statement of the body is flattened into the gaps of the enclosing body,
/// and its statements are emitted in a scope of their own, as the lambda scopes its locals in C#.
/// </para>
/// </remarks>
internal sealed class SyncGridMacroRule : IMacroTranspilerRule
{
    // The syncs of a body are Deterministic (GridSyncMode)
    private const string GridSync = GSharpInternalNames.Prelude.GridSync + "();";

    public bool TryTranspile(
        InvocationExpressionSyntax invocation,
        ExpressionStatementSyntax statement,
        GpuMacroCall call,
        ref TranspileContext context)
    {
        if (call is not { Kind: GpuMacroKind.SyncGrid, HasBody: true })
        {
            return false;
        }

        if (!GpuCodeConstraints.TryGetSyncGridBody(invocation, out var lambdaExpr))
        {
            var args = invocation.ArgumentList.Arguments;
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, args.Count > 0 ? args[0] : invocation,
                GpuCodeConstraints.SyncGridRequiresLambda);
            return false;
        }

        var statements = SyncGridBody.Flatten(lambdaExpr, context.Query.SemanticModel);

        // [WHY] Completely eliminate empty Gpu.SyncGrid(() => {}) as a No-op (zero CUDA C++ output).
        if (statements.HasExecutableStatements)
        {
            var index = 0;
            var bodyIds = new int[statements.BodyParents.Length];

            EmitPlannedBody(statements, bodyIndex: 0, bodyIds, ref index, ref context);
        }

        return true;
    }

    // [WHY] A body runs in the activation of the callable that holds it, but its loops are not own nodes of that
    // callable's plan (a lambda is planned by itself), so each body that is a block is planned here, the nested ones too,
    // and its counters are declared in the scope that holds its statements
    private static void EmitPlannedBody(
        SyncGridStatements statements,
        int bodyIndex,
        int[] bodyIds,
        ref int index,
        ref TranspileContext context)
    {
        if (!context.Emitter.Dialect.IsCuda || statements.Bodies[bodyIndex] is not { Parent: { } lambda } body)
        {
            EmitBody(statements, bodyIndex, bodyIds, ref index, counters: null, ref context);
            return;
        }

        // [WHY] An expression holds no loop, so it has no plan, but a read of the mask in it is still in the loops around
        // the macro call, as the block form of the body is
        if (body is ExpressionSyntax expression)
        {
            var enclosingKeys = ActiveMaskIterationEmitter.BeginExpressionBody(expression, ref context);
            try
            {
                EmitBody(statements, bodyIndex, bodyIds, ref index, counters: null, ref context);
            }
            finally
            {
                ActiveMaskIterationEmitter.EndCallable(enclosingKeys, ref context);
            }

            return;
        }

        if (body is not BlockSyntax block)
        {
            EmitBody(statements, bodyIndex, bodyIds, ref index, counters: null, ref context);
            return;
        }

        var enclosing = ActiveMaskIterationEmitter.BeginCallable(lambda, block, ref context, inPlace: true, out var plan);
        try
        {
            EmitBody(statements, bodyIndex, bodyIds, ref index, counters: plan, ref context);
        }
        finally
        {
            ActiveMaskIterationEmitter.EndCallable(enclosing, ref context);
        }
    }

    // Emits, in a scope, the statements of body bodyIndex from elements[index] on: its own statements, and the bodies
    // nested in it through EmitBody again. Returns with index at the first statement outside the body. A body that
    // returns declares its done flag first; a declaration that a guard would hide is declared there too. The scope of
    // a body starts with the iteration counters of counters, the plan of the body, when there is one.
    private static void EmitBody(
        SyncGridStatements statements,
        int bodyIndex,
        int[] bodyIds,
        ref int index,
        ActiveMaskIterationPlan? counters,
        ref TranspileContext context)
    {
        var elements = statements.Elements;
        var model = context.Query.SemanticModel;
        bodyIds[bodyIndex] = context.Emitter.SyncGridBodyCounter++;
        using (context.Emitter.Writer.Scope())
        {
            if (counters is not null)
            {
                ActiveMaskIterationEmitter.EmitDeclarations(counters, ref context);
            }

            if (statements.BodyHasReturn(bodyIndex))
            {
                context.Emitter.Writer.AppendLine($"bool {DoneFlagName(bodyIds[bodyIndex])} = false;");
            }

            DeclareSplitLocals(statements, bodyIndex, index, ref context);
            while (index < elements.Length && statements.IsWithin(elements[index].BodyIndex, bodyIndex))
            {
                var element = elements[index];
                if (element.BodyIndex == bodyIndex)
                {
                    EmitStatement(statements, index, bodyIds, ref context);
                    index++;
                }
                else
                {
                    var child = statements.ChildOnPath(element.BodyIndex, bodyIndex);
                    EmitPlannedBody(statements, child, bodyIds, ref index, ref context);
                }

                // The sync after a statement goes where the next statement is: after the scopes that end here, before
                // the ones that start with it
                if (index < elements.Length &&
                    statements.IsWithin(elements[index].BodyIndex, bodyIndex) &&
                    SyncGridBody.IsSyncPoint(elements, index - 1, model))
                {
                    context.Emitter.Writer.AppendLine(GridSync);
                }
            }
        }
    }

    // <type> <name>; for each declarator of the guarded declarations of the body and each out variable that a guarded
    // statement declares into the body, which the guards only assign
    private static void DeclareSplitLocals(SyncGridStatements statements, int bodyIndex, int first, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        for (var i = first;
             i < statements.Elements.Length && statements.IsWithin(statements.Elements[i].BodyIndex, bodyIndex);
             i++)
        {
            var element = statements.Elements[i];
            if (element.BodyIndex != bodyIndex || statements.GetGuardBodies(i, model).IsEmpty)
            {
                continue;
            }

            if (IsSplitDeclaration(statements, i, model, out var declaration))
            {
                foreach (var declarator in declaration.Declaration.Variables)
                {
                    DeclareLocal(declarator, declarator.Identifier, ref context);
                }
            }

            var outVariables = ImmutableArray.CreateBuilder<DeclarationExpressionSyntax>();
            SyncGridBody.AddMovedOutVariables(element.Node, outVariables);
            foreach (var variable in outVariables)
            {
                // Only single variable designations are collected (SyncGridBody.AddMovedOutVariables)
                var designation = (SingleVariableDesignationSyntax)variable.Designation;
                DeclareLocal(designation, designation.Identifier, ref context);
            }
        }
    }

    // <type> <name>;
    private static void DeclareLocal(SyntaxNode declaration, SyntaxToken identifier, ref TranspileContext context)
    {
        if (context.Query.SemanticModel.GetDeclaredSymbol<ILocalSymbol>(declaration) is not { } local)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, declaration,
                GpuCodeConstraints.SyncGridUnsplittableDeclaration);
            return;
        }

        StructOrdering.RegisterUsedStructIfApplicable(local.Type, ref context);
        SharedMemoryStorageType.Append(ref context, local.Type);
        context.Emitter.Writer.Append(' ');
        CppNameResolver.AppendDeclaredName(declaration, identifier, ref context);
        context.Emitter.Writer.AppendLine(";");
    }

    // One statement: in the guard of the bodies that returned before it, its returns rewritten, the label after it when it
    // returns; a split declaration only assigns its initializers
    private static void EmitStatement(SyncGridStatements statements, int index, int[] bodyIds, ref TranspileContext context)
    {
        var element = statements.Elements[index];
        var model = context.Query.SemanticModel;
        var guards = statements.GetGuardBodies(index, model);
        var bodyId = bodyIds[element.BodyIndex];
        var label = $"{GSharpInternalNames.Lowering.SyncGridNextLabelPrefix}{bodyId}_{index}";
        if (guards.IsEmpty)
        {
            EmitContent(statements, index, label, bodyId, guarded: false, ref context);
        }
        else
        {
            context.Emitter.Writer.Append("if");
            using (context.Emitter.Writer.Parentheses())
            {
                for (var g = 0; g < guards.Length; g++)
                {
                    context.Emitter.Writer.AppendIf(g > 0, "&&").Append($"!{DoneFlagName(bodyIds[guards[g]])}");
                }
            }

            context.Emitter.Writer.AppendLine();
            using (context.Emitter.Writer.Scope())
            {
                EmitContent(statements, index, label, bodyId, guarded: true, ref context);
            }
        }

        if (element.HasBodyReturn)
        {
            context.Emitter.Writer.AppendLine($"{label}:;");
        }
    }

    private static void EmitContent(
        SyncGridStatements statements,
        int index,
        string label,
        int bodyId,
        bool guarded,
        ref TranspileContext context)
    {
        var element = statements.Elements[index];
        var model = context.Query.SemanticModel;
        if (IsSplitDeclaration(statements, index, model, out var declaration))
        {
            // <name> = <initializer>; for each declarator with one
            foreach (var declarator in declaration.Declaration.Variables)
            {
                if (declarator.Initializer == null)
                {
                    continue;
                }

                CppNameResolver.AppendDeclaredName(declarator, declarator.Identifier, ref context);
                DeclarationTranspilerHelper.WriteDeclaratorInitializer(declarator, ref context);
                context.Emitter.Writer.AppendLine(";");
            }

            return;
        }

        var node = element.Node;
        var outVariables = ImmutableArray.CreateBuilder<DeclarationExpressionSyntax>();
        if (guarded)
        {
            SyncGridBody.AddMovedOutVariables(node, outVariables);
        }

        if (node is StatementSyntax statement && (element.HasBodyReturn || outVariables.Count > 0))
        {
            // The rewritten statement is outside the compilation; its annotations map it back to the user's source
            var rewritten = LoweringAnnotations.AnnotateOriginalSpans(statement, model.Compilation);
            if (element.HasBodyReturn)
            {
                rewritten = SyncGridBody.RewriteReturns(rewritten, DoneFlagName(bodyId), label);
            }

            // out var <name> -> out <name>, declared at the top of the body (DeclareSplitLocals)
            var moved = ImmutableArray.CreateBuilder<DeclarationExpressionSyntax>();
            if (guarded)
            {
                SyncGridBody.AddMovedOutVariables(rewritten, moved);
            }

            node = SyncGridBody.RewriteOutVariables(rewritten, moved);
        }

        context.Visitor.Visit(node);
        // The expression of an expression-bodied lambda is a statement of the body
        context.Emitter.Writer.AppendIf(node is ExpressionSyntax, ";").AppendLine();
    }

    // A guarded local declaration that is declared at the top of its body and assigned in the guard
    private static bool IsSplitDeclaration(
        SyncGridStatements statements,
        int index,
        SemanticModel model,
        [NotNullWhen(true)] out LocalDeclarationStatementSyntax? declaration)
    {
        declaration = statements.Elements[index].Node as LocalDeclarationStatementSyntax;
        return declaration != null &&
               SyncGridBody.CanSplit(declaration, model) &&
               !statements.GetGuardBodies(index, model).IsEmpty;
    }

    private static string DoneFlagName(int bodyId) => $"{GSharpInternalNames.Lowering.SyncGridDonePrefix}{bodyId}";
}
