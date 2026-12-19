using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.InvocationRules;

/// <summary>
/// Transpiles Kassyi.ZeroAlloc.Linq method invocations into their corresponding C++ Prelude equivalents.
/// </summary>
public sealed class StackLinqTranspilerRule : IInvocationTranspilerRule
{
    public bool TryTranspile(InvocationExpressionSyntax node, ref TranspileContext context, IMethodSymbol symbol)
    {
        if (!StackLinqHelper.IsStackLinqMethod(symbol))
        {
            return false;
        }

        // The indexed overloads map to WhereAt / SelectAt / CountAt / TakeWhileAt / SkipWhileAt
        var methodName = StackLinqHelper.IsIndexedOverload(symbol) ? symbol.Name + "At" : symbol.Name;

        // [WHY] An operator without a function in StackLinq.cuh would fail the C++ build without a Curius diagnostic; the
        // host-only operators are reported once, by ProhibitedApiRule
        if (!IsDefinedOnDevice(methodName) && !StackLinqHelper.IsHostOnly(symbol))
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node,
                $"{methodName} (a StackLinq operator that GPU code does not implement)");
            return true;
        }

        if (StackLinqHelper.TryGetUnsupportedElementType(symbol, out var elementFailure))
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, elementFailure);
            return true;
        }

        var sites = RegisterErrorSites(node, symbol, methodName, ref context);
        if (symbol.ReducedFrom != null && node.Expression is MemberAccessExpressionSyntax memberAccess)
        {
            TranspileReducedCall(node, memberAccess.Expression, symbol, symbol.ReducedFrom, methodName, sites, ref context);
        }
        else
        {
            TranspileStaticCall(node, symbol, methodName, sites, ref context);
        }

        return true;
    }

    /// <summary>
    /// The functions of <c>struct StackLinq</c> in <c>Resources/StackLinq.cuh</c> that an unfused call can name: the
    /// StackLinq operators with the indexed overloads renamed (<c>WhereAt</c>).
    /// </summary>
    internal static IReadOnlyCollection<string> DeviceOperators => s_deviceOperators;

    private static readonly HashSet<string> s_deviceOperators = new(StringComparer.Ordinal)
    {
        "AsStackEnumerable", "AsParallel",
        "Where", "WhereAt", "Select", "SelectAt", "Take", "Skip", "TakeWhile", "TakeWhileAt", "SkipWhile",
        "SkipWhileAt", "TakeLast", "SkipLast",
        "Count", "CountAt", "Any", "All", "Contains",
        "ElementAt", "ElementAtOrDefault", "First", "FirstOrDefault", "Single", "SingleOrDefault", "Last",
        "LastOrDefault",
        "Sum", "SumSequential", "Aggregate", "Max", "Min", "Average"
    };

    private static bool IsDefinedOnDevice(string methodName) => s_deviceOperators.Contains(methodName);

    // The check of the array a query starts from: AsStackEnumerable rejects a null array as C# does (null: no check)
    private static NullCheckSite? PlanSourceCheck(string methodName, ExpressionSyntax source,
        ref TranspileContext context) =>
        methodName == "AsStackEnumerable" ? ArrayNullCheckEmitter.PlanLinqSource(source, ref context) : null;

    // Registers the error sites of a trapping terminal; the ids are appended after its arguments (zero: no site)
    private static (uint First, uint Second) RegisterErrorSites(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        string methodName,
        ref TranspileContext context)
    {
        var table = context.Emitter.ErrorSites;
        if (table == null)
        {
            return (0u, 0u);
        }

        var model = context.Query.SemanticModel;
        var memberName = context.Emitter.CurrentMemberName ?? symbol.Name;
        var hasPredicate = StackLinqHelper.GetStageArgumentCount(symbol) > 0;
        switch (methodName)
        {
            case "ElementAt":
                return (
                    table.Register(node, model, memberName, ArgumentExceptionMessages.ElementAtIndex, "ElementAt"),
                    0u
                );
            case "First" when hasPredicate:
                return (table.Register(node, model, memberName, "Sequence contains no matching element", "First.Predicate"), 0u);
            case "First":
                return (table.Register(node, model, memberName, "Sequence contains no elements", "First"), 0u);
            case "Last" when hasPredicate:
                return (table.Register(node, model, memberName, "Sequence contains no matching element", "Last.Predicate"), 0u);
            case "Last":
            case "Aggregate" when !HasSeedParameter(symbol):
            case "Max":
            case "Min":
            case "Average":
                return (table.Register(node, model, memberName, "Sequence contains no elements", methodName), 0u);
            case "Single" when hasPredicate:
                return (
                    table.Register(node, model, memberName, "Sequence contains more than one matching element", "Single.MoreThanOneMatching"),
                    table.Register(node, model, memberName, "Sequence contains no matching element", "Single.NoMatching")
                );
            case "Single":
                return (
                    table.Register(node, model, memberName, "Sequence contains no elements", "Single.Empty"),
                    table.Register(node, model, memberName, "Sequence contains more than one element", "Single.MoreThanOne")
                );
            case "SingleOrDefault" when hasPredicate:
                return (table.Register(node, model, memberName, "Sequence contains more than one matching element", "SingleOrDefault.MoreThanOneMatching"), 0u);
            case "SingleOrDefault":
                return (table.Register(node, model, memberName, "Sequence contains more than one element", "SingleOrDefault.MoreThanOne"), 0u);
            default:
                return (0u, 0u);
        }
    }

    private static bool HasSeedParameter(IMethodSymbol symbol) =>
        symbol.Parameters
            .AsStackEnumerable()
            .Any(static p => p.Name == "seed");

    // ,<site>u[,<site>u]
    private static void AppendErrorSites((uint First, uint Second) sites, ref TranspileContext context)
    {
        if (sites.First == 0)
        {
            return;
        }

        context.Emitter.Writer.Append($",{sites.First}u");
        if (sites.Second != 0)
        {
            context.Emitter.Writer.Append($",{sites.Second}u");
        }
    }

    private static void TranspileReducedCall(
        InvocationExpressionSyntax node,
        ExpressionSyntax receiver,
        IMethodSymbol symbol,
        IMethodSymbol extension,
        string methodName,
        (uint First, uint Second) sites,
        ref TranspileContext context)
    {
        using var sequence = EvaluationOrder.BeginExtensionCall(
            ref context,
            node,
            receiver,
            extension.Parameters[0],
            node.ArgumentList.Arguments,
            symbol);

        AppendMethodName(methodName, ref context);
        using (context.Emitter.Writer.Parentheses())
        {
            AppendQuerySource(methodName, receiver, null, null, in sequence, ref context);

            var stageArgCount = StackLinqHelper.GetStageArgumentCount(symbol);
            for (var i = 0; i < stageArgCount; i++)
            {
                if (!StackLinqHelper.TryGetStageArgument(node, symbol, i, out var stageArg))
                {
                    throw new InvalidOperationException($"Stage argument {i} was not found.");
                }

                context.Emitter.Writer.Append(',');
                AppendStageArgument(stageArg, symbol.Parameters[i], in sequence, ref context);
            }

            AppendErrorSites(sites, ref context);
        }
    }

    private static void TranspileStaticCall(
        InvocationExpressionSyntax node,
        IMethodSymbol symbol,
        string methodName,
        (uint First, uint Second) sites,
        ref TranspileContext context)
    {
        using var sequence = EvaluationOrder.BeginCall(
            ref context,
            node,
            node.ArgumentList.Arguments,
            symbol,
            receiver: null,
            spillAll: false);

        if (!StackLinqHelper.TryFindArgument(node, symbol, 0, out var sourceArg))
        {
            throw new InvalidOperationException("Source argument was not found.");
        }

        AppendMethodName(methodName, ref context);
        using (context.Emitter.Writer.Parentheses())
        {
            AppendQuerySource(methodName, sourceArg.Expression, sourceArg, symbol.Parameters[0], in sequence,
                ref context);

            var stageArgCount = StackLinqHelper.GetStageArgumentCount(symbol);
            for (var i = 0; i < stageArgCount; i++)
            {
                if (!StackLinqHelper.TryGetStageArgument(node, symbol, i, out var stageArg))
                {
                    throw new InvalidOperationException($"Stage argument {i} was not found.");
                }

                context.Emitter.Writer.Append(',');
                AppendStageArgument(stageArg, symbol.Parameters[i + 1], in sequence, ref context);
            }

            AppendErrorSites(sites, ref context);
        }
    }

    private static void AppendMethodName(string methodName, ref TranspileContext context)
    {
        context.Emitter.Writer.Append("Kassyi::ZeroAlloc::Linq::StackLinq::");
        context.Emitter.Writer.Append(methodName);
    }

    // The source of the call (the receiver when argument is null): __curius_source_argument(<source>, <site>) when
    // AsStackEnumerable starts from an array that needs the check, else <source>
    private static void AppendQuerySource(
        string methodName,
        ExpressionSyntax source,
        ArgumentSyntax? argument,
        IParameterSymbol? parameter,
        in EvaluationOrder.CallSequence sequence,
        ref TranspileContext context)
    {
        if (PlanSourceCheck(methodName, source, ref context) is not { } site)
        {
            AppendSpan(source, argument, parameter, in sequence, ref context);
            return;
        }

        var writer = context.Emitter.Writer;
        writer.Append(CuriusInternalNames.Prelude.SourceArgument);
        using (writer.Parentheses())
        {
            AppendSpan(source, argument, parameter, in sequence, ref context);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, site);
        }
    }

    private static void AppendStageArgument(
        ArgumentSyntax stageArg,
        IParameterSymbol parameter,
        in EvaluationOrder.CallSequence sequence,
        ref TranspileContext context) =>
        AppendSpan(stageArg.Expression, stageArg, parameter, in sequence, ref context);

    // <operand>, or __curius_stackalloc_span(<operand>) for a stack array local, which a template parameter that
    // deduces CuriusArray<T> does not take as it is. The operand is the receiver of the call when argument is null
    private static void AppendSpan(
        ExpressionSyntax operand,
        ArgumentSyntax? argument,
        IParameterSymbol? parameter,
        in EvaluationOrder.CallSequence sequence,
        ref TranspileContext context)
    {
        if (!StackArrayLocals.NeedsView(operand, context.Query.SemanticModel))
        {
            AppendOperand(operand, argument, parameter, in sequence, ref context);
            return;
        }

        context.Emitter.Writer.Append(CuriusInternalNames.Prelude.StackAllocSpan);
        using (context.Emitter.Writer.Parentheses())
        {
            AppendOperand(operand, argument, parameter, in sequence, ref context);
        }
    }

    private static void AppendOperand(
        ExpressionSyntax operand,
        ArgumentSyntax? argument,
        IParameterSymbol? parameter,
        in EvaluationOrder.CallSequence sequence,
        ref TranspileContext context)
    {
        if (argument == null)
        {
            sequence.AppendReceiver(operand, byReference: false, ref context);
        }
        else
        {
            sequence.AppendArgument(argument, parameter, ref context);
        }
    }
}
