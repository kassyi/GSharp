using Kassyi.GSharp.Compiler.Ir.Bodies;

namespace Kassyi.GSharp.Compiler.Backends.Managed;

/// <summary>Caches the <see cref="IrManagedBodyResult"/> of a method, lowered on the first request.</summary>
internal sealed class IrManagedBodyCache
{
    private IrManagedBodyResult? _result;
    private Type? _dialectType;

    /// <summary>
    /// Returns the cached result for <paramref name="profile"/>, lowering <paramref name="front"/> on the first
    /// request.
    /// </summary>
    /// <exception cref="InvalidOperationException">A different dialect type was passed than the first request's.</exception>
    public IrManagedBodyResult For(ManagedBodyProfile profile, IrBodyFront front)
    {
        var dialectType = profile.DecisionDialect.GetType();
        if (_dialectType is { } existing && existing != dialectType)
        {
            throw new InvalidOperationException("The managed route was requested with another dialect type.");
        }

        if (_result is not { } result)
        {
            _dialectType = dialectType;
            result = IrManagedBodyLowering.TryLower(front, profile, CancellationToken.None);
            _result = result;
        }

        return result;
    }
}
