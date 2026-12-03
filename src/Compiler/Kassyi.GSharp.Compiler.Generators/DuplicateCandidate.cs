#nullable enable
using System.Collections.Immutable;

namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>A method a pull request added, with the methods that already existed at its base and look like the same helper.</summary>
/// <param name="Added">The added method, as it is at the head.</param>
/// <param name="Existing">The existing methods, as they are at the base: a body that equals the added one first, then those with a close name.</param>
/// <param name="SameChange">The other methods of the same pull request with the same body.</param>
internal sealed record DuplicateCandidate(
    MethodRecord Added,
    ImmutableArray<MethodRecord> Existing,
    ImmutableArray<MethodRecord> SameChange);
