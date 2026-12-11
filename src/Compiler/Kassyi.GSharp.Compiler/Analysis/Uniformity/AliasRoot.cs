namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>Where a struct whose field an alias assigns is (<see cref="FieldAttachment"/>).</summary>
internal enum AliasRoot
{
    None,
    Held,
    RefParameter
}
