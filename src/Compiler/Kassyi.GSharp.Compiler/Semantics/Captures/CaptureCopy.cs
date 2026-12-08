namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>A captured variable that is copied into the closure (it outlives its scope and cannot change in the copy).</summary>
/// <param name="Node">The assignment, argument or returned value that keeps the closure.</param>
/// <param name="Variable">The captured variable.</param>
/// <param name="Function">The lambda or local function that captures it.</param>
/// <param name="Holder">The local that keeps the closure, or null.</param>
internal readonly record struct CaptureCopy(SyntaxNode Node, ISymbol Variable, SyntaxNode Function, ISymbol? Holder);
