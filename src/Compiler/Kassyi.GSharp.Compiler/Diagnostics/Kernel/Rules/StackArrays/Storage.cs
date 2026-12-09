using Microsoft.CodeAnalysis;

namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>
/// A storage that a value may refer to: the C++ scope it lives in, and its name in the message. A stack array is a
/// storage of its own. The variable that a lambda or a local function captures by reference is one too
/// (<see cref="Variable"/>, captured by <see cref="Function"/>): the closure refers to the C++ variable, which ends
/// with
/// <see cref="Scope"/>, the shorter of the C++ scope and the C# lifetime of one instance of the variable.
/// </summary>
/// <param name="Scope">The node whose end ends the storage.</param>
/// <param name="Name">The name that a message gives the storage.</param>
/// <param name="Variable">
/// The captured local, parameter or local function, or null for a stack array.
/// </param>
/// <param name="Function">The lambda or local function that captures <paramref name="Variable"/>.</param>
/// <param name="ViaLocalFunction">
/// Whether <paramref name="Variable"/> is captured by a local function that <paramref name="Function"/> calls, not by
/// <paramref name="Function"/> itself.
/// </param>
/// <param name="ViaClosure">
/// Whether this stack array is reached through a lambda or local function that captures it, not by naming it: a value
/// that is returned from inside such a function hands it on to the caller of that function, which uses it while the
/// array lives when the array is declared outside the function.
/// </param>
internal readonly record struct Storage(
    SyntaxNode Scope,
    string Name,
    ISymbol? Variable = null,
    SyntaxNode? Function = null,
    bool ViaLocalFunction = false,
    bool ViaClosure = false)
{
    /// <summary>Whether this is a variable captured by a closure.</summary>
    public bool IsCaptured => Variable != null;
}
