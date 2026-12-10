namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>Memory that a call may write, as <see cref="MemoryUniformity"/> records it.</summary>
/// <param name="Kind">How the call reaches the memory.</param>
/// <param name="Operation">
/// The location (<see cref="MemoryCallTargetKind.ByReference"/>) or the reference to the memory (an argument or the
/// receiver); none for <see cref="MemoryCallTargetKind.Field"/>.
/// </param>
/// <param name="Memory">The value index of the memory of a <see cref="MemoryCallTargetKind.Field"/>.</param>
/// <param name="Ordinal">The ordinal of the parameter that receives it, or -1.</param>
/// <param name="Field">
/// The field or auto-property of a <see cref="MemoryCallTargetKind.Field"/> as declared (its original definition), the
/// key of the callee's summary (<see cref="CalleeVariance.FieldMemoryAtExit"/>); none for a property whose getter
/// returns another field, which may reach the memory of any field.
/// </param>
internal readonly record struct MemoryCallTarget(
    MemoryCallTargetKind Kind,
    IOperation? Operation,
    int Memory = -1,
    int Ordinal = -1,
    ISymbol? Field = null);
