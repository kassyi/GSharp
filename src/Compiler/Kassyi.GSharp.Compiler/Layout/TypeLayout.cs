namespace Kassyi.GSharp.Compiler.Layout;

/// <summary>Byte size and alignment of a type.</summary>
/// <param name="Size">The size in bytes.</param>
/// <param name="Alignment">The alignment in bytes.</param>
/// <param name="PackFloor">
/// The alignment that <c>#pragma pack</c> cannot lower: nvcc keeps the alignment of a type declared with
/// <c>__builtin_align__</c> (<c>float2</c>, <c>float4</c>, ...) and of every struct that holds one. 1 for any other type.
/// </param>
public readonly record struct TypeLayout(int Size, int Alignment, int PackFloor = 1);
