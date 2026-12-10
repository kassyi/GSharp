namespace Kassyi.GSharp.Compiler.Ir.Splitting;

/// <summary>
/// Where the temporaries of a split plan live across the split: it decides which values and locations the plan can keep.
/// </summary>
internal enum IrSpillForm
{
    /// <summary>
    /// The frame of the CPU state machine: a field per temporary, which holds a value only. A reference or a ref struct
    /// cannot be stored in it.
    /// </summary>
    Frame,

    /// <summary>
    /// The stack of one GPU thread (the CPU stack models): a temporary is a local of the method, which holds a
    /// reference and a ref struct across the split as well.
    /// </summary>
    Stack
}
