using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;

namespace Kassyi.GSharp.Compiler.Backends.Managed;

/// <summary>
/// The lowered IR body of a method for the managed route: front-end result, route profile, decided body and decision
/// context. The managed route does not sequence the body.
/// </summary>
internal sealed class IrManagedBody(IrBodyFront front, ManagedBodyProfile profile, IrMethod decided,
    IrDecisionContext decisions)
{
    /// <summary>The shared front-end result.</summary>
    public IrBodyFront Front { get; } = front;

    /// <summary>The route profile this body was lowered for.</summary>
    public ManagedBodyProfile Profile { get; } = profile;

    /// <summary>The decided IR body read by the managed writer.</summary>
    public IrMethod Decided { get; } = decided;

    /// <summary>The decision context used to decide this body.</summary>
    public IrDecisionContext Decisions { get; } = decisions;
}
