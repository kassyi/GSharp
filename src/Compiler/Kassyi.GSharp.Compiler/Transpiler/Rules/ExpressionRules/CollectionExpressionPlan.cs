namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>
/// What a collection expression whose target is a struct with <c>Add</c> writes
/// (<see cref="CollectionExpressionAddCalls.Plan"/>): the struct, the constructor that C# calls first, and one
/// <c>Add</c> call (or the reason it has none) for each element, in the written order.
/// </summary>
/// <param name="Type">The struct that is created, without <see cref="Nullable{T}"/>.</param>
/// <param name="Constructor">The declared constructor that C# calls first; null for the default one.</param>
/// <param name="Elements">The elements, in the written order.</param>
internal readonly record struct CollectionExpressionPlan(
    ITypeSymbol Type,
    IMethodSymbol? Constructor,
    CollectionElementPlan[] Elements);

/// <summary>
/// One element of <see cref="CollectionExpressionPlan"/>: the call of an <c>Add</c> with its value, or the loop that
/// calls it for each item of a spread element.
/// </summary>
/// <param name="Element">The element of the tree being transpiled (a lowered tree too).</param>
/// <param name="Original">The element of the user's source, where a failure is reported.</param>
/// <param name="Add">The call of the <c>Add</c>; for a spread element the call for one item.</param>
/// <param name="SpreadSource">The expression that a spread element spreads; null for any other element.</param>
/// <param name="SpreadFailure">
/// Why a spread element has no loop (GSH0003); null when it has one, and for any other element.
/// </param>
/// <param name="ItemConversion">
/// How an item of a spread element becomes the argument of the <c>Add</c>; <see cref="SpreadItemConversion.None"/> for
/// any other element.
/// </param>
internal readonly record struct CollectionElementPlan(
    CollectionElementSyntax Element,
    CollectionElementSyntax Original,
    CollectionAddPlan Add,
    ExpressionSyntax? SpreadSource,
    string? SpreadFailure,
    SpreadItemConversion ItemConversion = default);

/// <summary>
/// The conversion that C# applies to each item of a spread element to give it to the <c>Add</c>: none when the item
/// already has the parameter type, an implicit numeric conversion (<see cref="UserDefined"/> is null), or the
/// user-defined operator <see cref="UserDefined"/>.
/// </summary>
/// <param name="Converts">Whether the item is converted to the parameter type before the call.</param>
/// <param name="UserDefined">The user-defined conversion operator; null for none or a numeric conversion.</param>
internal readonly record struct SpreadItemConversion(bool Converts, IMethodSymbol? UserDefined)
{
    /// <summary>The item is passed as it is.</summary>
    public static SpreadItemConversion None => default;
}
