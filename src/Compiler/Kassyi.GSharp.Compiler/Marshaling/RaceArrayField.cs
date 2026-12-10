namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// A field of a struct argument that holds an array of unmanaged elements and that the launcher can name, which the
/// managed launch hands to the race detector as a memory range (<see cref="KernelParameterShape.RaceFields"/>).
/// </summary>
/// <param name="Name">The field name as a C# identifier.</param>
/// <param name="ElementTypeName">The fully qualified element type.</param>
internal readonly record struct RaceArrayField(string Name, string ElementTypeName);
