namespace Kassyi.GSharp.Compiler.Generators;

/// <summary>
/// Represents a mapped type entry in a YAML dialect definition, with optional byte size and alignment.
/// <paramref name="ForcedAlign"/> marks a type whose alignment <c>#pragma pack</c> cannot lower (a CUDA vector type
/// declared with <c>__builtin_align__</c>).
/// </summary>
public readonly record struct DialectTypeMapping(
    string CppType,
    int? Size = null,
    int? Align = null,
    bool ForcedAlign = false)
{
    public bool HasLayout => Size.HasValue && Align.HasValue;
}
