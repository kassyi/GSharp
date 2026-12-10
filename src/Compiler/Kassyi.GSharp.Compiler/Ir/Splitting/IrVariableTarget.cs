namespace Kassyi.GSharp.Compiler.Ir.Splitting;

/// <summary>How a stack reaches the variable that is the receiver of a call or an indexer.</summary>
internal enum IrVariableTarget
{
    /// <summary>Not a variable (a call result, a property value): a value, evaluated before the arguments.</summary>
    NotAVariable,

    /// <summary>A local or a by-value parameter, or a field of one: it stays where it stands and is read at the call.</summary>
    InPlace,

    /// <summary>A ref, in or ref readonly local or parameter, or a field of one: selected once into a reference.</summary>
    ByReference
}
