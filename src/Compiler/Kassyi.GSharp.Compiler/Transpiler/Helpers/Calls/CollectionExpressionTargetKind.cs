namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Calls;

/// <summary>How G# writes a collection expression, decided by the type it is converted to.</summary>
internal enum CollectionExpressionTargetKind
{
    /// <summary>The target type is missing or an error type (a C# error); nothing is decided.</summary>
    Unresolved,

    /// <summary>An array, a span or a pointer: the elements fill a storage that the statement prelude declares.</summary>
    Storage,

    /// <summary>A struct with <c>[CollectionBuilder]</c>: the builder takes the elements as a span.</summary>
    Builder,

    /// <summary>
    /// A struct with <c>[CollectionBuilder]</c> whose method takes more than the span (the form of a C# 15
    /// <c>with(...)</c> element): not translated; the braced list reports the <c>with</c> element.
    /// </summary>
    BuilderWithArguments,

    /// <summary>A struct that implements <c>IEnumerable</c> and has <c>Add</c>: C# calls <c>Add</c> for each element.</summary>
    AddCalls,

    /// <summary>A class or an interface: C# creates a reference-type value, which device code cannot represent.</summary>
    HeapObject,

    /// <summary>
    /// A type parameter without a <c>struct</c> or <c>class</c> constraint. The closed copy of a generic declaration has
    /// a concrete type here, so only a path outside the copies reaches it; the transpiler stops there.
    /// </summary>
    TypeParameter
}
