using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>
/// Writes the bounds check of an element of a stack array or an <c>[InlineArray]</c> (<see cref="ElementBounds"/>): the
/// index goes through <c>__gsharp_element_index(&lt;index&gt;, &lt;length&gt;, &lt;site&gt;)</c>, which returns it
/// unchanged inside the array and fails outside it, so that the element is still written as <c>array[index]</c>.
/// </summary>
internal static class ElementBoundsEmitter
{
    /// <summary>
    /// Writes the index of the element access <paramref name="node"/>, through the check when it needs one
    /// (<see cref="ElementBounds.TryGetCheckedLength"/>), as it is otherwise (<see cref="ArrayElementIndex.Append"/>).
    /// </summary>
    public static void AppendIndex(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        var index = node.ArgumentList.Arguments[0].Expression;
        if (!ElementBounds.TryGetCheckedLength(node, context.Query.SemanticModel, out var length))
        {
            ArrayElementIndex.Append(index, ref context);
            return;
        }

        var site = ArrayNullCheckEmitter.PlanSite(node, null, ElementBounds.SiteMessage, ElementBounds.TrapKind,
            ref context);
        var writer = context.Emitter.Writer;
        writer.Append(GSharpInternalNames.Prelude.ElementIndex);
        using (writer.Parentheses())
        {
            ArrayElementIndex.Append(index, ref context);
            writer.Append(", ");
            writer.Append(length);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, site);
        }
    }

    /// <summary>
    /// The check of the index of the store into the element <paramref name="node"/> of a stack array, planned with a
    /// site of <paramref name="table"/> (or a message naming the place when the method has no table);
    /// <see langword="null"/> when the store needs none.
    /// </summary>
    public static ElementBound? PlanBound(ElementAccessExpressionSyntax node, SemanticModel model,
        ErrorSiteTable? table, string? currentMemberName)
    {
        if (!ElementBounds.TryGetCheckedLength(node, model, out var length))
        {
            return null;
        }

        return new ElementBound(
            length,
            ArrayNullCheckEmitter.PlanSite(node, null, ElementBounds.SiteMessage, ElementBounds.TrapKind, model,
                table, currentMemberName));
    }

    /// <summary>
    /// Writes <c>__gsharp_element_index(__gsharp_seq_&lt;index&gt;, &lt;length&gt;, &lt;site&gt;)</c>, the index of a
    /// store whose array and index were evaluated into temporaries.
    /// </summary>
    public static void AppendIndexOfTemp(in ElementBound bound, int index, SourceWriter writer)
    {
        writer.Append(GSharpInternalNames.Prelude.ElementIndex);
        using (writer.Parentheses())
        {
            EvaluationOrder.AppendTempName(writer, index);
            writer.Append(", ");
            writer.Append(bound.Length);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, bound.Site);
        }
    }
}
