namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>The token sequence of a body after <see cref="BodyNormalizer"/>, and how many tokens it has.</summary>
/// <param name="Shape">The tokens joined by a space: parameter and local names replaced by <c>$0</c>, <c>$1</c>, ...</param>
/// <param name="TokenCount">The number of tokens in <paramref name="Shape"/>.</param>
/// <param name="IsForwarder">Whether the body only returns or runs one call.</param>
internal readonly record struct NormalizedBody(string Shape, int TokenCount, bool IsForwarder);
