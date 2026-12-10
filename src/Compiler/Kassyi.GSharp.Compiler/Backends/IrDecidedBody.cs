using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Decisions;

namespace Kassyi.GSharp.Compiler.Backends;

/// <summary>A decided IR body and the context that decided it.</summary>
internal readonly record struct IrDecidedBody(IrMethod Decided, IrDecisionContext Decisions);
