namespace Kassyi.GSharp.Compiler.Marshaling;

/// <summary>
/// A field of a <c>ref</c> struct parameter that the caller may pass for a <c>ref</c> array parameter beside it
/// (<c>Launch(ref s, ref s.Inner.Items)</c>), which the launchers then give the parameter as its slot
/// (<see cref="ArrayReferenceWriteBack"/>).
/// </summary>
/// <param name="StructOrdinal">The ordinal of the struct parameter.</param>
/// <param name="Path">The field as a C# member access below the struct (<c>Inner.Items</c>).</param>
internal readonly record struct StructFieldAlias(int StructOrdinal, string Path);
