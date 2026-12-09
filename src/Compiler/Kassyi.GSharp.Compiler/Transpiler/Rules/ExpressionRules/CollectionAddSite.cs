namespace Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

/// <summary>Where the <c>Add</c> of <see cref="CollectionAddPlan"/> is called: the form that C# writes it for.</summary>
internal enum CollectionAddSite
{
    /// <summary>An element of a collection initializer (<c>new T { a, b }</c>).</summary>
    Initializer,

    /// <summary>An element of a collection expression (<c>[a, b]</c>).</summary>
    Expression,
}
