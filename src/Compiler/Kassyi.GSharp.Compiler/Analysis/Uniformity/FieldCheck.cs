namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// What <see cref="FieldAttachment.Check"/> finds: whether the fields detach, whether a struct leaves the method, and
/// the aliases callees make in the structs it passes them by ref.
/// </summary>
internal readonly record struct FieldCheck(
    bool Detaches,
    bool StoresStructs,
    ImmutableArray<FieldAlias> Held,
    ImmutableArray<FieldAlias> Exported);
