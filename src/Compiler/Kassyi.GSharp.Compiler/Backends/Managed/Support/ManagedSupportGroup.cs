using Kassyi.GSharp.Compiler.Ir;

namespace Kassyi.GSharp.Compiler.Backends.Managed.Support;

/// <summary>
/// Whether a family of managed writer support rules covers <paramref name="node"/>; when it does,
/// <paramref name="support"/> says whether it is spelled and its shape.
/// </summary>
internal delegate bool ManagedSupportGroup(IrNode node, IrNode? parent, ManagedBodyProfile profile,
    out IrSupport support);
