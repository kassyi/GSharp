namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>A C# source file to scan for repeated bodies.</summary>
/// <param name="Path">The path relative to the scanned root, with <c>/</c> separators; it is the first part of a member label.</param>
/// <param name="Text">The text of the file.</param>
public readonly record struct CloneSource(string Path, string Text);
