namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// The C++ spelling of an element of a <see cref="System.ValueTuple"/>: the device type <c>System_ValueTuple</c> has the
/// fields <c>Item1</c> to <c>Item7</c> and <c>Rest</c>, so the element at index <c>i</c> (from 0, a name the user gave
/// it included) is <c>Rest.</c> written <c>i / 7</c> times followed by <c>Item{i % 7 + 1}</c>.
/// </summary>
internal static class TupleElementNames
{
    /// <summary>
    /// The member path of the element at <paramref name="index"/> (from 0) of a tuple: <c>Item3</c>, or
    /// <c>Rest.Item2</c> for the ninth element.
    /// </summary>
    public static string SpellIndex(int index)
    {
        using var writer = new SourceWriter();
        for (var rest = 0; rest < index / 7; rest++)
        {
            writer.Append("Rest.");
        }

        writer.Append($"Item{index % 7 + 1}");
        return writer.ToString();
    }

    /// <summary>
    /// The member path of <paramref name="field"/> when it is an element of a tuple type (<c>pair.A</c> is
    /// <c>Item1</c>, <c>t.Item9</c> is <c>Rest.Item2</c>), otherwise <see langword="null"/> (the <c>Rest</c> field
    /// itself, and the fields of any other type).
    /// </summary>
    public static string? TrySpell(IFieldSymbol field)
    {
        if (field.ContainingType is not { IsTupleType: true } tuple)
        {
            return null;
        }

        var target = field.CorrespondingTupleField ?? field;
        var elements = tuple.TupleElements;
        for (var i = 0; i < elements.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(elements[i].CorrespondingTupleField ?? elements[i], target))
            {
                continue;
            }

            using var writer = new SourceWriter();
            for (var rest = 0; rest < i / 7; rest++)
            {
                writer.Append("Rest.");
            }

            writer.Append($"Item{i % 7 + 1}");
            return writer.ToString();
        }

        return null;
    }
}
