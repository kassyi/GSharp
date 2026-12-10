using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// Writes a collection expression whose target is a struct with <c>Add</c> (<c>Acc a = [x, y];</c>) the way C# builds
/// it: the struct is created, then each element is evaluated and added by a call of the <c>Add</c> that C# binds for it.
/// </summary>
/// <remarks>
/// [WHY] A braced list does not call <c>Add</c>: with fewer elements than fields it filled the fields, with more it did
/// not build, and an empty one skipped a declared constructor. C# creates the struct, then evaluates each element and
/// calls <c>Add</c> before it evaluates the next one (Roslyn lowers it as a sequence), and a spread element adds each of
/// its items in turn. The same order is written as the statements of an immediately invoked lambda, so the C++ order of
/// evaluation of its operands does not matter (#1984).
/// </remarks>
internal static class CollectionExpressionAddCalls
{
    private const string SpreadOverUnsupportedSource =
        "a spread element over a source other than an array, a Span or a ReadOnlySpan in a collection expression " +
        "of a struct with Add";

    private const string SpreadItemConversionUnsupported =
        "a spread element in a collection expression of a struct with Add whose items need a conversion to the " +
        "parameter type of Add other than a numeric or a user-defined one";

    private const string UnsupportedElement =
        "a with element in a collection expression of a struct with Add";

    /// <summary>
    /// Writes <paramref name="node"/>, a collection expression of <paramref name="target"/>:
    /// <c>([&amp;]() { T __gsharp_tmp...; &lt;element, Add&gt;... return __gsharp_tmp; }())</c>, or the created struct
    /// alone for <c>[]</c>.
    /// </summary>
    public static void Append(CollectionExpressionSyntax node, CollectionExpressionTarget target,
        ref TranspileContext context)
    {
        var plan = Plan(node, target, ref context);
        if (plan.Elements.Length == 0)
        {
            ObjectCreationHelper.AppendStructCreation(node, plan.Type, plan.Constructor, null, ref context);
            return;
        }

        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Writer.Append("[&]() ");
            using (context.Emitter.Writer.Scope())
            {
                ObjectCreationHelper.AppendAggregateTempDeclaration(node, plan.Type, plan.Constructor, null,
                    ref context);
                foreach (var element in plan.Elements)
                {
                    AppendElement(element, ref context);
                }

                context.Emitter.Writer.Append($"return {GSharpInternalNames.Lowering.AggregateTemp}; ");
            }

            context.Emitter.Writer.Append("()");
        }
    }

    /// <summary>
    /// Decides what <paramref name="node"/> writes: the <c>Add</c> of each element, as C# binds it on the node of the
    /// user's source.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The collection expression does not map to the source (lowering changed its elements), or an element binds to
    /// no <c>Add</c>.
    /// </exception>
    public static CollectionExpressionPlan Plan(CollectionExpressionSyntax node, CollectionExpressionTarget target,
        ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (!model.TryGetOriginalNode(node, out var mapped, out var originalModel) ||
            mapped is not CollectionExpressionSyntax original ||
            original.Elements.Count != node.Elements.Count ||
            target.Type is not INamedTypeSymbol type)
        {
            throw new InvalidOperationException("A collection expression does not map to the source.");
        }

        var adds = CollectionExpressionAdds.Find(original, originalModel);
        var constructor = originalModel.GetOperation(original) is ICollectionExpressionOperation
        {
            ConstructMethod: { IsImplicitlyDeclared: false } declared
        }
            ? declared
            : null;
        var elements = new CollectionElementPlan[node.Elements.Count];
        for (var i = 0; i < elements.Length; i++)
        {
            elements[i] = PlanElement(node.Elements[i], original.Elements[i], adds[i], model, originalModel,
                context.Emitter.Dialect);
        }

        return new CollectionExpressionPlan(
            StructTypeSubstitution.SubstituteTypeParameters(type, context.Emitter.CurrentStructType,
                model.Compilation) ?? type,
            constructor,
            elements);
    }

    private static CollectionElementPlan PlanElement(CollectionElementSyntax element, CollectionElementSyntax original,
        IMethodSymbol? add, SemanticModel model, SemanticModel originalModel, ITranspilerDialect dialect)
    {
        if (element is not (ExpressionElementSyntax or SpreadElementSyntax))
        {
            return new CollectionElementPlan(element, original, default, null, UnsupportedElement);
        }

        if (add is null)
        {
            throw new InvalidOperationException("An element of a collection expression binds to no Add method.");
        }

        switch (element)
        {
            case ExpressionElementSyntax { Expression: var value } when original is ExpressionElementSyntax
            {
                Expression: var originalValue
            }:
                return new CollectionElementPlan(
                    element,
                    original,
                    CollectionInitializerElements.Plan(add, value, originalValue, model, originalModel, dialect,
                        CollectionAddSite.Expression),
                    null,
                    null);
            case SpreadElementSyntax { Expression: var source } when original is SpreadElementSyntax
            {
                Expression: var originalSource
            }:
                if (!originalModel.GetTypeSymbol(originalSource).TryGetArrayLikeElementType(out var itemType))
                {
                    return new CollectionElementPlan(element, original, default, source, SpreadOverUnsupportedSource);
                }

                var addPlan = CollectionInitializerElements.Plan(add, source, originalSource, model, originalModel,
                    dialect, CollectionAddSite.Expression);
                if (addPlan.Failure != CollectionAddFailure.None)
                {
                    return new CollectionElementPlan(element, original, addPlan, source, null);
                }

                return PlanItemConversion(itemType, addPlan.Arguments[0].ParameterType, model.Compilation) switch
                {
                    { } conversion => new CollectionElementPlan(element, original, addPlan, source, null, conversion),
                    _ => new CollectionElementPlan(element, original, addPlan, source, SpreadItemConversionUnsupported)
                };
            default:
                throw new InvalidOperationException("An element of a collection expression is not mapped to the source.");
        }
    }

    // C# converts each item of a spread element to the parameter type of Add as it would an argument: an identity needs
    // nothing, an implicit numeric or a user-defined conversion is written, any other form (a nullable, a reference or a
    // boxing conversion) has no form here
    private static SpreadItemConversion? PlanItemConversion(ITypeSymbol itemType, ITypeSymbol parameterType,
        Compilation compilation)
    {
        var conversion = compilation.ClassifyCommonConversion(itemType, parameterType);
        if (conversion.IsIdentity)
        {
            return SpreadItemConversion.None;
        }

        if (conversion is { Exists: true, IsImplicit: true, IsNumeric: true })
        {
            return new SpreadItemConversion(true, null);
        }

        return conversion is { Exists: true, IsImplicit: true, IsUserDefined: true, MethodSymbol: { } method } &&
               itemType.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T
            ? new SpreadItemConversion(true, method)
            : null;
    }

    // <temporaries>; <Add>(&__gsharp_tmp, <temporary>); or the loop of a spread element
    private static void AppendElement(CollectionElementPlan element, ref TranspileContext context)
    {
        if (element.SpreadFailure is { } failure)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, element.Original, failure);
            context.Visitor.AppendUnsupportedPlaceholder(element.Element);
            ObjectInitializerAssignments.AppendStatementEnd(lineBreaks: false, ref context);
            return;
        }

        if (element.SpreadSource is { } source && element.Add.Failure == CollectionAddFailure.None)
        {
            AppendSpread(element, source, ref context);
            return;
        }

        var value = element.Element is ExpressionElementSyntax expression ? expression.Expression : element.SpreadSource;
        CollectionInitializerElements.AppendElement(value ?? (SyntaxNode)element.Element, null, element.Add, lineBreaks: false,
            ref context);
    }

    // for (auto __gsharp_foreach_e_<n> : <source>) { <Add>(&__gsharp_tmp, __gsharp_foreach_e_<n>); }
    // [WHY] The loop of a foreach over the same source (null array and default segment checks included); C# calls Add
    // for each item in turn
    private static void AppendSpread(CollectionElementPlan element, ExpressionSyntax source,
        ref TranspileContext context)
    {
        var item = GSharpInternalNames.Lowering.ForEachElementPrefix + context.Emitter.ForEachElementCounter++;
        context.Emitter.Writer.Append("for");
        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Writer.Append($"auto {item} : ");
            SegmentCheck.AppendForEachSource(source, ref context);
        }

        context.Emitter.Writer.Append(' ');
        using (context.Emitter.Writer.Scope())
        {
            var plan = element.Add;
            var argument = plan.Arguments[0];
            var passed = item;
            if (element.ItemConversion.Converts)
            {
                // <parameter type> __gsharp_seq_<n> = <conversion>(<item>); the argument that C# gives to Add
                var temp = EvaluationOrder.BeginTypedDeclaration(ref context, reference: false, argument.ParameterType);
                if (element.ItemConversion.UserDefined is { } conversion)
                {
                    UserDefinedConversionHelper.AppendConversionCall(conversion, item, ref context);
                }
                else
                {
                    context.Emitter.Writer.Append(item);
                }

                context.Emitter.Writer.Append("; ");
                passed = GSharpInternalNames.Lowering.SequenceTempPrefix + temp;
            }

            CppNameResolver.AppendSymbolName(plan.Method, ref context);
            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Writer.AppendIf(plan.ReceiverByReference, "&");
                context.Emitter.Writer.Append(GSharpInternalNames.Lowering.AggregateTemp).Append(',');
                context.Emitter.Writer.AppendIf(argument.ByReference, "&");
                context.Emitter.Writer.Append(passed);
            }

            context.Emitter.Writer.Append("; ");
        }
    }
}
