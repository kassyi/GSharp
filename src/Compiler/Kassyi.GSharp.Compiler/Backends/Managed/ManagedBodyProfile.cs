using Kassyi.GSharp.Compiler.Ir.Bodies;

namespace Kassyi.GSharp.Compiler.Backends.Managed;

/// <summary>
/// The route shape of the managed C# backend: the route, the split policy and the dialect that the decisions of the body
/// are made for. It reads no flag of the dialect; the writer reads none of the decisions that depend on it.
/// </summary>
internal sealed class ManagedBodyProfile
{
    private ManagedBodyProfile(ITranspilerDialect decisionDialect) => DecisionDialect = decisionDialect;

    /// <summary>The backend route, always <see cref="IrBodyRoute.Managed"/>.</summary>
    public IrBodyRoute Route => IrBodyRoute.Managed;

    /// <summary>The split policy applied to scanned bodies: a body that splits is not written by this route.</summary>
    public IrSplitPolicy Splits => IrSplitPolicy.ExcludeEverySplit;

    /// <summary>The dialect the decisions of the body are made for.</summary>
    public ITranspilerDialect DecisionDialect { get; }

    /// <summary>Returns the managed body profile whose decisions are made for <paramref name="decisionDialect"/>.</summary>
    public static ManagedBodyProfile Create(ITranspilerDialect decisionDialect) => new(decisionDialect);
}
