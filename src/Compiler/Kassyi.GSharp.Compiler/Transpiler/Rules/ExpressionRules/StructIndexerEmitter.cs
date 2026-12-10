using System.Buffers;
using Kassyi.GSharp.Compiler.Transpiler.Helpers.Calls;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Writes the use of an indexer of a struct that G# emits as a call of its accessor member function
/// (<see cref="IndexerAccessorCall"/>): a read as <c>s.get_Item(i)</c>, a simple assignment statement as
/// <c>s.set_Item(i, v)</c>. Any other write, and an indexer that G# does not write, is GSH0003 at the use.
/// </summary>
internal static class StructIndexerEmitter
{
    /// <summary>
    /// Writes <paramref name="node"/> when it reads or writes an indexer of a struct; <see langword="false"/> for any
    /// other element access.
    /// </summary>
    public static bool TryTranspileAccess(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        if (!TryGetIndexer(node, ref context, out var indexer))
        {
            return false;
        }

        // The write of a compound assignment or a step reaches the access as its operand
        if (!TryCheckUsable(indexer, node, ref context))
        {
            return true;
        }

        if (PropertyAccessorCall.IsAssignmentTarget(node) || indexer.GetMethod is not { } getter)
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerWrite, ref context);
            return true;
        }

        var arguments = node.ArgumentList.Arguments;
        using var sequence = EvaluationOrder.BeginCall(ref context, arguments, getter, node.Expression,
            spillAll: false);
        AppendReceiver(node, indexer, ref context);
        context.Emitter.Writer.Append('.').AppendCppName(CppName.Member(IndexerAccessorCall.GetAccessorName(getter)));
        using (context.Emitter.Writer.Parentheses())
        {
            AppendArguments(node, indexer, getter, in sequence, ref context);
        }

        return true;
    }

    /// <summary>
    /// Writes <paramref name="node"/> when its target is an indexer of a struct; <see langword="false"/> for any other
    /// assignment.
    /// </summary>
    public static bool TryTranspileAssignment(AssignmentExpressionSyntax node, ref TranspileContext context)
    {
        if (node.Left.UnwrapParentheses() is not ElementAccessExpressionSyntax access ||
            !TryGetIndexer(access, ref context, out var indexer))
        {
            return false;
        }

        if (!TryCheckUsable(indexer, access, ref context))
        {
            return true;
        }

        if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
            node.Parent is not ExpressionStatementSyntax ||
            indexer.SetMethod is not { } setter)
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerWrite, ref context);
            return true;
        }

        if (ArgumentsInterfereWithValue(access, node.Right, ref context))
        {
            DeconstructionAssignment.Fail(node, GpuCodeConstraints.StructIndexerInterference, ref context);
            return true;
        }

        // C++17 evaluates the receiver of the call before its arguments, and the arguments do not interfere
        AppendReceiver(access, indexer, ref context);
        context.Emitter.Writer.Append('.').AppendCppName(CppName.Member(IndexerAccessorCall.GetAccessorName(setter)));
        using (context.Emitter.Writer.Parentheses())
        {
            var written = default(EvaluationOrder.CallSequence);
            AppendArguments(access, indexer, setter, in written, ref context);
            context.Emitter.Writer.AppendIf(indexer.Parameters.Length > 0, ",");
            context.Visitor.Visit(node.Right);
        }

        return true;
    }

    private static bool TryGetIndexer(ElementAccessExpressionSyntax access, ref TranspileContext context,
        [NotNullWhen(true)] out IPropertySymbol? indexer)
    {
        indexer = context.Query.SemanticModel.GetSymbol(access) as IPropertySymbol;
        return IndexerAccessorCall.IsStructIndexer(indexer, context.Emitter.Dialect);
    }

    // The indexer that G# writes: declared in this compilation, with parameters the accessor functions can take
    private static bool TryCheckUsable(IPropertySymbol indexer, ElementAccessExpressionSyntax access,
        ref TranspileContext context)
    {
        var reason = IndexerAccessorCall.GetUnsupportedReason(indexer);
        if (reason == null &&
            (indexer.DeclaringSyntaxReferences.IsEmpty ||
             !context.Query.SemanticModel.Compilation.ContainsSyntaxTree(indexer.DeclaringSyntaxReferences[0].SyntaxTree)))
        {
            reason = GpuCodeConstraints.ImportedStructIndexer;
        }

        if (reason == null)
        {
            return true;
        }

        DeconstructionAssignment.Fail(access, reason, ref context);
        return false;
    }

    // <receiver>, or <struct type>(<receiver>) when C# calls the getter on a copy of a readonly receiver (#610)
    private static void AppendReceiver(ElementAccessExpressionSyntax access, IPropertySymbol indexer,
        ref TranspileContext context)
    {
        var copyType = IndexerAccessorCall.PlanCopyType(access, indexer, context.Query.SemanticModel,
            context.Emitter.CurrentStructType);
        if (copyType is null)
        {
            context.Visitor.Visit(access.Expression);
            return;
        }

        context.Emitter.Dialect.AppendType(ref context, copyType);
        using (context.Emitter.Writer.Parentheses())
        {
            context.Visitor.Visit(access.Expression);
        }
    }

    // The arguments in the order of the parameters, each the argument that C# binds to the parameter (by name or by
    // position); an optional parameter that the access omits takes its default value
    private static void AppendArguments(ElementAccessExpressionSyntax access, IPropertySymbol indexer,
        IMethodSymbol accessor, in EvaluationOrder.CallSequence sequence, ref TranspileContext context)
    {
        var arguments = access.ArgumentList.Arguments;
        var parameters = indexer.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            var hasArgument = false;
            for (var j = 0; j < arguments.Count && !hasArgument; j++)
            {
                if (accessor.FindParameter(arguments, j)?.Ordinal == i)
                {
                    sequence.AppendArgument(arguments[j], parameters[i], ref context);
                    hasArgument = true;
                }
            }

            if (!hasArgument)
            {
                OmittedArgument.Plan(parameters[i], access, context.Query.SemanticModel, visitsDefaultSyntax: true)
                    .Append(parameters[i], ref context);
            }

            context.Emitter.Writer.AppendIf(i < parameters.Length - 1, ",");
        }
    }

    // Whether two of the receiver (when it has effects of its own), the arguments and the value interfere: the call
    // would evaluate them in an order C++ does not fix
    private static bool ArgumentsInterfereWithValue(ElementAccessExpressionSyntax access, ExpressionSyntax value,
        ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var arguments = access.ArgumentList.Arguments;
        var hasReceiver = access.Expression.UnwrapParentheses() is not (IdentifierNameSyntax or ThisExpressionSyntax);
        var count = arguments.Count + (hasReceiver ? 2 : 1);
        var effects = ArrayPool<ExpressionEffects>.Shared.Rent(count);
        try
        {
            var next = 0;
            if (hasReceiver)
            {
                effects[next++] = ExpressionEffects.Of(access.Expression, model);
            }

            foreach (var argument in arguments)
            {
                effects[next++] = ExpressionEffects.Of(argument.Expression, model);
            }

            effects[next] = ExpressionEffects.Of(value, model);
            return EvaluationOrder.LastSpilledOperand(effects.AsSpan(0, count)) >= 0;
        }
        finally
        {
            ArrayPool<ExpressionEffects>.Shared.Return(effects, clearArray: true);
        }
    }
}
