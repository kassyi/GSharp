using Microsoft.CodeAnalysis;

namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>
/// A use that lets a storage outlive its scope: where to report it, the storage, and the use. <paramref name="Captured"/>
/// is the captured variable that outlives its scope, or null for a stack array; <paramref name="Holder"/> is the local
/// that keeps the closure, when the use stores it in one.
/// </summary>
internal readonly record struct Finding(
    SyntaxNode Node,
    string Name,
    string Reason,
    Storage? Captured = null,
    ISymbol? Holder = null);
