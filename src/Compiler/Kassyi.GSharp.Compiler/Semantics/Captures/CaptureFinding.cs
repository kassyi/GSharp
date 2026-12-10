namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>A captured variable that outlives its scope and cannot be copied: the use that keeps the closure, and
/// why.</summary>
/// <param name="Node">The assignment, argument or returned value that keeps the closure.</param>
/// <param name="Variable">The captured variable.</param>
/// <param name="Function">The lambda or local function that captures it.</param>
/// <param name="Holder">The local that keeps the closure, or null.</param>
/// <param name="Reason">Why the variable is not copied.</param>
internal readonly record struct CaptureFinding(
    SyntaxNode Node,
    ISymbol Variable,
    SyntaxNode Function,
    ISymbol? Holder,
    CaptureEscapeReason Reason);
