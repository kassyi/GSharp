namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>One struct definition or <c>Dispose</c> definition, with the includes that writing it required.</summary>
/// <param name="Type">The struct.</param>
/// <param name="Text">The text.</param>
/// <param name="Includes">The <c>#include</c> targets that the text needs.</param>
/// <param name="Failed">
/// Whether writing it met a construct that could not be emitted; only this struct's record fails for it, not the
/// function or the struct whose transpilation wrote it.
/// </param>
/// <param name="InternalError">The message of the exception that stopped writing it, or an empty string.</param>
/// <param name="DeferredText">
/// The bodies of a struct of a cycle (<see cref="StructEmissionGroup.DefersBodies"/>), which follow the definitions of
/// the whole cycle, or an empty string: <paramref name="Text"/> then only declares them.
/// </param>
/// <param name="CycleGroup">
/// The C++ names of the structs of the cycle that this struct is in (itself included, in the order they are defined),
/// or empty for a struct outside a cycle: a record of one of them holds the text of all of them.
/// </param>
internal readonly record struct StructSourcePart(
    INamedTypeSymbol Type,
    string Text,
    EquatableArray<string> Includes,
    bool Failed,
    string InternalError,
    string DeferredText = "",
    EquatableArray<string> CycleGroup = default);
