#nullable enable
using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>A file a pull request added or modified.</summary>
/// <param name="Path">The path of the file.</param>
/// <param name="HeadText">The text of the file at the head.</param>
/// <param name="AddedLines">The 1-based numbers of the lines the pull request added to the file.</param>
internal sealed record ChangedSource(string Path, string HeadText, ImmutableHashSet<int> AddedLines);
