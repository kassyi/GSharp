namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// One argument that the value a kernel assigned to a <c>ref</c> / <c>out</c> array parameter may lie within, and how
/// the launcher turns the argument into that value.
/// </summary>
/// <param name="Ordinal">The argument's parameter ordinal.</param>
/// <param name="Conversion">How the argument becomes a value of the parameter's type.</param>
internal readonly record struct ArrayReferenceCandidate(int Ordinal, ArrayReferenceConversion Conversion);
