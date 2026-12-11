namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>Transpiles the switch statement and its sections to CUDA C++.</summary>
internal static class SwitchStatementTranspilers
{
    /// <summary>The GSH0003 text for a switch on a <c>Nullable&lt;T&gt;</c> that holds a barrier in a section, on the CPU state machine.</summary>
    public const string NullableSwitchAcrossBarrier =
        "a switch on a Nullable value with a barrier in a section on the CPU state machine (switch on its Value after testing HasValue, or build with GSharpNativeBarrierModel=Stack)";

    /// <summary>
    /// Transpiles a switch statement and its case sections into C++ switch-case syntax.
    /// </summary>
    /// <remarks>
    /// A local that one section declares and another uses is declared in a block around the switch (#795):
    /// <c>{ &lt;declarations&gt; switch (...) { ... } }</c>.
    /// </remarks>
    public static void TranspileSwitchStatement(SwitchStatementSyntax node, ref TranspileContext context)
    {
        if (node.HasAnnotations(LoweringAnnotations.NullableSwitchAcrossBarrierAnnotationKind))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node.Expression, NullableSwitchAcrossBarrier);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        ActiveMaskIterationEmitter.EmitSwitchResets(node, ref context);
        if (!SwitchSectionLocals.ReportAndFindSharedLocals(node, ref context))
        {
            TranspileSwitchBlock(node, ref context);
            return;
        }

        using (context.Emitter.Writer.Scope())
        {
            SwitchSectionLocals.WriteDeclarations(node, ref context);
            TranspileSwitchBlock(node, ref context);
        }
    }

    private static void TranspileSwitchBlock(SwitchStatementSyntax node, ref TranspileContext context)
    {
        StatementPrelude.Emit(node.Expression, ref context);
        var switchId = ++context.Emitter.SwitchIdCounter;
        context.Emitter.ActiveSwitchIds.Push(switchId);

        if (IsNullable(node.Expression, context.Query.SemanticModel))
        {
            TranspileNullableSwitch(node, switchId, ref context);
            context.Emitter.ActiveSwitchIds.Pop();
            return;
        }

        context.Emitter.Writer.Append("switch");
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(node.Expression);
        }

        TranspileSections(node, ref context);
        context.Emitter.ActiveSwitchIds.Pop();
    }

    /// <summary>
    /// Whether <paramref name="label"/> is <c>case null:</c> of a switch statement on a <c>Nullable&lt;T&gt;</c>.
    /// </summary>
    public static bool IsNullCaseOfNullableSwitch(CaseSwitchLabelSyntax label, SemanticModel model) =>
        IsNullOfNullableSwitch(label.Value, model);

    /// <summary>
    /// Whether <paramref name="value"/> is the <c>null</c> of a <c>case null:</c> or a <c>goto case null;</c> in a
    /// switch statement on a <c>Nullable&lt;T&gt;</c> (a <c>case null:</c> on a pointer is not).
    /// </summary>
    public static bool IsNullOfNullableSwitch(ExpressionSyntax value, SemanticModel model) =>
        value.UnwrapParentheses().IsKind(SyntaxKind.NullLiteralExpression) &&
        value.FirstAncestorOrSelf<SwitchStatementSyntax>() is { } statement &&
        IsNullable(statement.Expression, model);

    private static bool IsNullable(ExpressionSyntax expression, SemanticModel model) =>
        model.GetTypeSymbol(expression) is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    // C# tests HasValue once and switches on the value (Roslyn's decision DAG), and a null goes to case null, else to
    // default, else past the switch:
    // { auto __gsharp_seq_0 = <value>; if (!__gsharp_seq_0.HasValue) goto <label of null or default>;
    //   switch (__gsharp_seq_0.Value) { ... } }
    // (switch (0) for a value that is not an integer, char, bool or enum)
    private static void TranspileNullableSwitch(SwitchStatementSyntax node, int switchId, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.Scope())
        {
            var temp = EvaluationOrder.DeclareTemp(ref context, node.Expression, reference: false);
            var target = FindNullTarget(node);
            if (target != null)
            {
                writer.Append("if(!");
                EvaluationOrder.AppendTempName(writer, temp);
                writer.AppendLine(
                    $".HasValue) goto {GSharpInternalNames.Lowering.SwitchStatePrefix}{switchId}_state_{target};");
            }
            else
            {
                writer.Append("if(");
                EvaluationOrder.AppendTempName(writer, temp);
                writer.AppendLine(".HasValue)");
            }

            writer.Append("switch");
            using (writer.Parentheses())
            {
                if (IsSwitchableValue(context.Query.SemanticModel.GetTypeSymbol(node.Expression)))
                {
                    EvaluationOrder.AppendTempName(writer, temp);
                    writer.Append(".Value");
                }
                else
                {
                    // A struct, float or double value is not a C++ switch operand, and no constant case can name it
                    // (such a label reports GSH0003): only case null and default are left, and a value goes to default
                    writer.Append('0');
                }
            }

            TranspileSections(node, ref context);
        }
    }

    // Whether the Value of a Nullable<T> can be the operand of a C++ switch: an integer, char, bool or enum
    private static bool IsSwitchableValue(ITypeSymbol? nullableType) =>
        nullableType?.UnwrapNullable() is { } type &&
        (type.TypeKind == TypeKind.Enum ||
         type.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 or
             SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or
             SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Char or
             SpecialType.System_Boolean or SpecialType.System_IntPtr or SpecialType.System_UIntPtr);

    // The state label that a null value of a switch on a Nullable<T> jumps to: case null, else default, else none
    private static string? FindNullTarget(SwitchStatementSyntax node)
    {
        var hasDefault = false;
        foreach (var section in node.Sections)
        {
            foreach (var label in section.Labels)
            {
                if (label is CaseSwitchLabelSyntax caseLabel &&
                    caseLabel.Value.UnwrapParentheses().IsKind(SyntaxKind.NullLiteralExpression))
                {
                    return SwitchStateLabel.NullSuffix;
                }

                hasDefault |= label is DefaultSwitchLabelSyntax;
            }
        }

        return hasDefault ? "default" : null;
    }

    private static void TranspileSections(SwitchStatementSyntax node, ref TranspileContext context)
    {
        context.Emitter.Writer.AppendLine();
        using (context.Emitter.Writer.Scope())
        {
            foreach (var section in node.Sections)
            {
                context.Visitor.Visit(section);
            }
        }
    }

    /// <summary>
    /// Transpiles the labels and statements within a switch case section.
    /// </summary>
    public static void TranspileSwitchSection(SwitchSectionSyntax node, ref TranspileContext context)
    {
        foreach (var label in node.Labels)
        {
            context.Visitor.Visit(label);
            context.Emitter.Writer.AppendLine();
        }

        using (context.Emitter.Writer.Scope())
        {
            JumpedOverDeclarations.WriteDeclarations(node.Statements, ref context);
            ActiveMaskIterationEmitter.EmitSwitchSectionIncrement(node, ref context);
            // The local functions that the block around the switch declares (#842) are written there
            var shared = node.Parent is SwitchStatementSyntax switchStatement
                ? SwitchSectionSharedNames.GetSharedFunctions(switchStatement, context.Query.SemanticModel)
                : null;
            var localFunctions = LocalFunctionOrder.Create(
                node.Statements,
                0,
                context.Query.SemanticModel,
                shared
            );
            for (var i = 0; i < node.Statements.Count; i++)
            {
                var stmt = node.Statements[i];
                if (localFunctions != null && localFunctions.TryWriteStatement(i, ref context))
                {
                    continue;
                }

                ActiveMaskIterationEmitter.EmitResets(stmt, ref context);
                if (stmt is BlockSyntax nested && !CppBlockScopes.IsWrittenWithoutBraces(nested))
                {
                    context.Visitor.VisitStatementOrBlock(nested);
                }
                else
                {
                    context.Visitor.Visit(stmt);
                }

                context.Emitter.Writer.AppendLine();
            }
        }
    }
}
