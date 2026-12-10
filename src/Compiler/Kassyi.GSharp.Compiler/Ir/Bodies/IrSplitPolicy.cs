namespace Kassyi.GSharp.Compiler.Ir.Bodies;

/// <summary>How a backend route treats split calls found during the IR body scan.</summary>
internal enum IrSplitPolicy
{
    /// <summary>Any call whose split classification is split makes the body ineligible.</summary>
    ExcludeEverySplit,

    /// <summary>
    /// A split call is no reason: the route spells a barrier, a warp operation and a suspending call as the ordinary
    /// calls they are, so the scan ignores the split calls it found.
    /// </summary>
    SpellAsCalls,

    /// <summary>
    /// A block barrier that stands alone as a statement is no reason: the route spells it where it stands. Every other
    /// split call (a barrier inside an expression, a warp operation, a suspending call) still makes the body ineligible.
    /// </summary>
    BlockBarrierInPlace
}
