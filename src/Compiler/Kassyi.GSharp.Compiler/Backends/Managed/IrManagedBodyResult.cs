using Kassyi.GSharp.Compiler.Ir.Bodies;

namespace Kassyi.GSharp.Compiler.Backends.Managed;

/// <summary>
/// The outcome of lowering an <see cref="IrBodyFront"/> for the managed route: either an eligible
/// <see cref="IrManagedBody"/> or the first reason the body is ineligible.
/// </summary>
internal sealed class IrManagedBodyResult(IrManagedBody? body, IrBodyIneligibility reason, string detail,
    ImmutableArray<IrSupportKey> unsupported)
{
    /// <summary>The lowered IR body when <see cref="Reason"/> is <see cref="IrBodyIneligibility.None"/>.</summary>
    public IrManagedBody? Body { get; } = (body is null) == (reason != IrBodyIneligibility.None)
        ? body
        : throw new ArgumentException("Body presence must match whether the reason is None.");

    /// <summary>
    /// Why the body did not take the IR route, or <see cref="IrBodyIneligibility.None"/> when eligible.
    /// </summary>
    public IrBodyIneligibility Reason { get; } = reason;

    /// <summary>The detail of <see cref="Reason"/>, or empty when the reason has none.</summary>
    public string Detail { get; } = detail;

    /// <summary>
    /// Every node key the route cannot spell in pre-order when <see cref="Reason"/> is
    /// <see cref="IrBodyIneligibility.UnsupportedForm"/>.
    /// </summary>
    public ImmutableArray<IrSupportKey> Unsupported { get; } = unsupported;

    /// <summary>Creates an eligible result holding <paramref name="body"/>.</summary>
    public static IrManagedBodyResult Eligible(IrManagedBody body) =>
        new(body, IrBodyIneligibility.None, "", ImmutableArray<IrSupportKey>.Empty);

    /// <summary>Creates an ineligible result with no unsupported keys.</summary>
    public static IrManagedBodyResult Ineligible(IrBodyIneligibility reason, string detail) =>
        new(null, reason, detail, ImmutableArray<IrSupportKey>.Empty);
}
