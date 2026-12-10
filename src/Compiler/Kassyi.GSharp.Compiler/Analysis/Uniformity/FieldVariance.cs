namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// How far the memory that a field or auto-property names may differ where a device function returns (C9), as its
/// summary (<see cref="CalleeVariance"/>) holds it.
/// </summary>
/// <param name="Field">
/// The field or auto-property as declared (its original definition), so that every construction of a generic struct
/// finds it.
/// </param>
/// <param name="Variance">The variance of its memory where the function returns.</param>
internal readonly record struct FieldVariance(ISymbol Field, ThreadVariance Variance);
