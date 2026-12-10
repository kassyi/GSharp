namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// A field of a struct that a device function reaches through a <c>ref</c> or <c>out</c> parameter, made to refer to
/// the memory of another field (<c>args.Buffer = args.TemporaryBuffer</c>), as its summary
/// (<see cref="CalleeVariance.FieldAliases"/>) holds it. Both are keys of the summary
/// (<see cref="MemoryValues.TryGetFieldKey"/>).
/// </summary>
/// <param name="Field">The field assigned.</param>
/// <param name="Other">The field whose memory it now refers to.</param>
internal readonly record struct FieldAlias(ISymbol Field, ISymbol Other);
