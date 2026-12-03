#nullable enable

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>The token sequence of a body after <see cref="BodyNormalizer"/>, and how many tokens it has.</summary>
/// <param name="Shape">The key of the token sequence (a SHA-256 hash, see <see cref="ShapeHasher"/>): parameter and local names replaced by <c>$0</c>, <c>$1</c>, ... before hashing.</param>
/// <param name="TokenCount">The number of tokens hashed into <paramref name="Shape"/>.</param>
/// <param name="IsForwarder">Whether the body only returns or runs one call.</param>
internal readonly record struct NormalizedBody(string Shape, int TokenCount, bool IsForwarder);
