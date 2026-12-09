using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel;

/// <summary>
/// Finds the forms where a call that splits the CPU state machine stands after a value or a reference that C#
/// evaluates first and that the frame of the state machine cannot carry across the split (GSH0062).
/// </summary>
/// <remarks>
/// [WHY] The frame holds values only (a ref local or a ref struct variable across a split is GSH0039). The lowering
/// hoists a split out of its statement and runs everything that C# evaluates before it afterwards, unless it spills
/// that into a frame temporary. A variable that a call, a property or an indexer selects by reference, and a ref
/// struct value, cannot be spilled, so the statement is split in the syntax passes, which evaluate the split first: the
/// target is selected and the value is made after the split, in another order than C# defines, and no diagnostic says
/// so. Roslyn rejects the same forms across <c>await</c> and <c>yield</c> (CS8178, CS4007). Where the stack models
/// keep such a reference or a span in a local of the thread's stack, the form is accepted (#2105).
/// </remarks>
internal static class FrameUnholdableSplitContexts
{
    /// <summary>The GSH0062 context of a split in the value assigned to a variable that a call or a property selects.</summary>
    public const string RefReturnTargetContext =
        "in a value assigned to a variable that a call or a property selects by reference";

    /// <summary>The GSH0062 context of a split after a ref struct value that the same expression evaluates first.</summary>
    public const string RefStructValueContext =
        "after an earlier operand of the same expression evaluated a ref struct value";

    /// <summary>What GSH0062 reports: the node it points at, the callee and the placement and context texts.</summary>
    internal readonly record struct Report(SyntaxNode Node, string CalleeName, string Placement, string Context);

    private readonly record struct SplitCall(IInvocationOperation Call, string Placement);

    /// <summary>
    /// The report for an assignment whose target is a variable that a call, a property or an indexer selects by
    /// reference (or a field of one) and whose value holds a split, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] C# selects the target before it evaluates the value (§12.21.2): <c>GetSlot(i) = Left() &amp;&amp;
    /// Right()</c> calls <c>GetSlot</c> first. The frame cannot keep the reference across the split, so the CPU state
    /// machine would call it after <c>Right</c>.
    /// </remarks>
    public static Report? FindRefReturnTargetSplit(AssignmentExpressionSyntax assignment, SemanticModel model,
        bool buildsCpuPaths)
    {
        if (!HasInvocation(assignment.Right) ||
            model.GetSafeOperation(assignment) is not IAssignmentOperation operation ||
            operation.Value.Syntax is not ExpressionSyntax value ||
            !SelectsVariableByReference(operation.Target, value, model))
        {
            return null;
        }

        return FindFirstSplit(operation.Value, model, buildsCpuPaths) is { } split
            ? new Report(assignment.Left, split.Call.TargetMethod.Name, split.Placement, RefReturnTargetContext)
            : null;
    }

    /// <summary>
    /// The report for <paramref name="invocation"/> when it is a split that another operand of its expression
    /// follows, one that evaluates a ref struct value (a span that a call returns, the receiver of a method of it)
    /// before it, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// [WHY] <c>data.AsSpan(a).Slice(Shuffle(x), 1)</c> makes the span first. The frame cannot hold a ref struct, so
    /// the split would run before the span is made, and its operands would be evaluated after the split. A ref
    /// struct variable that the user declares is GSH0039's. Only the first split after the value reports, so that a
    /// value followed by two splits is reported once.
    /// </remarks>
    public static Report? FindHeldRefStructValue(InvocationExpressionSyntax invocation, SemanticModel model,
        bool buildsCpuPaths)
    {
        // Most calls split nothing: the symbol decides before an operation tree is made for the call
        if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol callee ||
            !Splits(callee, model.Compilation, buildsCpuPaths) ||
            model.GetSafeOperation(invocation) is not IInvocationOperation call ||
            ClassifySplit(call, model, buildsCpuPaths) is not { } split)
        {
            return null;
        }

        var child = (IOperation)call;
        for (var parent = call.Parent; parent != null && !EndsEvaluation(parent); child = parent, parent = parent.Parent)
        {
            // Only the condition runs before both branches of ?:, and it is a bool
            if (parent is IConditionalOperation)
            {
                continue;
            }

            var held = FindHeldValue(parent, child);
            if (held != null && IsFirstSplitAfter(parent, held, child, model, buildsCpuPaths, call))
            {
                // The value of a named or modified argument, not the argument with its name or modifier
                var node = held is IArgumentOperation argument ? argument.Value.Syntax : held.Syntax;
                return new Report(node, call.TargetMethod.Name, split.Placement, RefStructValueContext);
            }
        }

        return null;
    }

    // The first child of parent before child that evaluates a ref struct value that is not a variable
    private static IOperation? FindHeldValue(IOperation parent, IOperation child)
    {
        foreach (var earlier in parent.ChildOperations)
        {
            if (earlier == child)
            {
                return null;
            }

            // The target of an assignment is a variable or a setter call, not a value that an operand holds
            if (parent is IAssignmentOperation assignment && earlier == assignment.Target)
            {
                continue;
            }

            if (IsRefStructValue(earlier))
            {
                return earlier;
            }
        }

        return null;
    }

    // A call result, a creation or a conversion of such a value. A variable (a local span, a ref returned span) is kept
    // in a local, which GSH0039 and the cross-barrier rules report
    private static bool IsRefStructValue(IOperation operation)
    {
        var value = operation is IArgumentOperation argument ? argument.Value : operation;
        if (value.Type is not { IsRefLikeType: true })
        {
            return false;
        }

        while (value is IConversionOperation { IsImplicit: true } or IParenthesizedOperation)
        {
            value = value is IConversionOperation conversion
                ? conversion.Operand
                : ((IParenthesizedOperation)value).Operand;
        }

        return !value.IsVariable();
    }

    private static bool IsFirstSplitAfter(IOperation parent, IOperation held, IOperation lastChild,
        SemanticModel model, bool buildsCpuPaths, IInvocationOperation call)
    {
        var seen = false;
        foreach (var sibling in parent.ChildOperations)
        {
            seen |= sibling == held;
            if (seen && sibling != held && FindFirstSplit(sibling, model, buildsCpuPaths) is { } first)
            {
                return first.Call == call;
            }

            if (sibling == lastChild)
            {
                break;
            }
        }

        return true;
    }

    // A statement ends what one expression evaluates (a call in a lambda body is reported at the call itself, so it
    // never reaches this check)
    private static bool EndsEvaluation(IOperation operation) =>
        operation.Syntax is StatementSyntax or MemberDeclarationSyntax;

    // A call, a property or an indexer that returns by reference, a ref conditional, and a field, an inline array
    // element, a setter or a tuple element of such a variable. An element of a span that is a variable is the span's
    // own, kept in a local. The value is what the target waits for: a ref conditional that the split cannot reorder is
    // left alone
    private static bool SelectsVariableByReference(IOperation? target, ExpressionSyntax value, SemanticModel model) =>
        target switch
        {
            IParenthesizedOperation parenthesized => SelectsVariableByReference(parenthesized.Operand, value, model),
            ITupleOperation tuple => tuple.Elements
                .AsStackEnumerable()
                .Any((Value: value, Model: model), static (element, s) =>
                    SelectsVariableByReference(element, s.Value, s.Model)),
            IInvocationOperation call => call.TargetMethod.RefKind != RefKind.None,
            IPropertyReferenceOperation { Property.RefKind: not RefKind.None } property =>
                property.Instance is not { Type.IsRefLikeType: true } || !property.Instance.IsVariable(),
            // A setter that a variable selected by reference receives: C# selects the variable before the value. A ref
            // struct value is made before the value as well and the frame cannot keep it
            IPropertyReferenceOperation { Instance: { } instance } =>
                IsRefStructValue(instance) || SelectsVariableByReference(instance, value, model),
            IFieldReferenceOperation { Field.IsStatic: false, Instance: { } instance } =>
                SelectsVariableByReference(instance, value, model),
            IInlineArrayAccessOperation inlineArray =>
                SelectsVariableByReference(inlineArray.Instance, value, model),
            IConditionalOperation { IsRef: true } conditional => !StaysInPlace(conditional, value, model),
            _ => false
        };

    // The condition and the places of the branches are read again after the split, so they stay in place only when
    // nothing before the value could differ then: no call, no read of memory or of a variable that the value writes
    // (a constant, or an unaliased local or by-value parameter that the value does not write)
    private static bool StaysInPlace(IConditionalOperation conditional, ExpressionSyntax value, SemanticModel model)
    {
        if (conditional.Syntax is not ConditionalExpressionSyntax syntax || HasInvocation(syntax))
        {
            return false;
        }

        // [WHY] No call writes a local that has no other name, so what the value writes among the locals is only what it
        // assigns by name; the "every local" of an unknown call is left out, or a sync intrinsic would reject any condition
        var effects = ExpressionEffects.Of(value, model);
        var writes = effects.Writes;
        writes.AllLocals = false;
        var later = new ExpressionEffects(effects.Reads, writes, effects.MayThrow);
        return !syntax.DescendantNodesAndSelf()
                   .AsStackEnumerable()
                   .Any(model, static (node, m) => node is IdentifierNameSyntax identifier &&
                                                    !IsUnaliasedOrNotAVariable(identifier, m)) &&
               !ExpressionEffects.Of(syntax.Condition, model).DataInterferesWith(later) &&
               !PlaceEffects(syntax.WhenTrue, model).DataInterferesWith(later) &&
               !PlaceEffects(syntax.WhenFalse, model).DataInterferesWith(later);
    }

    // [WHY] The place 'a[i]' is named by the variable a and the value of i; the element itself is not read when the place
    // is chosen, so a call that writes memory does not move it (the indexer of a span reads memory in OfLocation)
    private static ExpressionEffects PlaceEffects(ExpressionSyntax branch, SemanticModel model)
    {
        var place = branch is RefExpressionSyntax reference ? reference.Expression : branch;
        if (place is not ElementAccessExpressionSyntax element)
        {
            return ExpressionEffects.OfLocation(place, model);
        }

        // The variable that is indexed is read as the variable alone: a span or an array variable is not its elements
        var receiver = ExpressionEffects.Of(element.Expression, model);
        var reads = receiver.Reads;
        reads.Memory = false;
        reads.AllLocals = false;
        var effects = new ExpressionEffects(reads, default);
        foreach (var argument in element.ArgumentList.Arguments)
        {
            effects = effects.Union(ExpressionEffects.Of(argument.Expression, model));
        }

        return effects;
    }

    private static bool IsUnaliasedOrNotAVariable(IdentifierNameSyntax identifier, SemanticModel model) =>
        model.GetSymbol(identifier) is not (ILocalSymbol or IParameterSymbol) ||
        // [WHY] An array or class variable that the conditional only indexes is named by the 'ref' of its own branches,
        // which the alias scan counts as another name (a span is held by GSH0039); its elements are what the effect check below compares
        model.GetTypeSymbol(identifier) is { IsReferenceType: true } or { IsRefLikeType: true } ||
        Lowering.SpilledArguments.IsUnaliasedVariable(identifier, model);

    private static bool HasInvocation(SyntaxNode expression) =>
        expression.DescendantNodesAndSelf()
            .AsStackEnumerable()
            .Any(static node => node is InvocationExpressionSyntax);

    // The first call in evaluation order (operands before the call) that splits the state machine and that GSH0062 does
    // not report on its own: a call in a lambda, a local function or another context that no state is made for is
    // reported at the call itself, so ClassifySplit skips it
    private static SplitCall? FindFirstSplit(IOperation operation, SemanticModel model, bool buildsCpuPaths)
    {
        foreach (var child in operation.ChildOperations)
        {
            if (FindFirstSplit(child, model, buildsCpuPaths) is { } found)
            {
                return found;
            }
        }

        return operation is IInvocationOperation call ? ClassifySplit(call, model, buildsCpuPaths) : null;
    }

    // A warp shuffle is run in place by CUDA, so a project without CPU paths accepts it
    private static bool Splits(IMethodSymbol callee, Compilation compilation, bool buildsCpuPaths)
    {
        var intrinsic = SyncIntrinsicClassifier.Classify(callee);
        return intrinsic.SplitsStateMachine
            ? intrinsic.Kind != SyncIntrinsicKind.WarpShuffle || buildsCpuPaths
            : SuspensionAnalysis.IsSuspendingFunction(callee, compilation);
    }

    private static SplitCall? ClassifySplit(IInvocationOperation call, SemanticModel model, bool buildsCpuPaths)
    {
        var callee = call.TargetMethod;
        var intrinsic = SyncIntrinsicClassifier.Classify(callee);
        var isWarpShuffle = intrinsic.Kind == SyncIntrinsicKind.WarpShuffle;
        if (call.Syntax is not InvocationExpressionSyntax invocation || RemovedCalls.IsInRemovedCall(invocation, model))
        {
            return null;
        }

        if (!Splits(callee, model.Compilation, buildsCpuPaths))
        {
            return null;
        }

        // A device function with a by-reference argument that a call selects is reported at that argument
        if (!isWarpShuffle && BarrierUsageAnalyzer.FindNonVariableByReferenceArgument(invocation, model) != null)
        {
            return null;
        }

        // A call at a place that GSH0062 already reports at the call itself is not reported again
        var (suspendingContext, shuffleContext) = BarrierUsageAnalyzer.FindUnsupportedContexts(invocation, model);
        if ((isWarpShuffle ? shuffleContext : suspendingContext) != null)
        {
            return null;
        }

        return new SplitCall(call, isWarpShuffle
            ? SplitPointPlacement.GetWarpCallee(intrinsic.Shuffle)
            : SplitPointPlacement.SuspendingDeviceFunctionCallee);
    }
}
