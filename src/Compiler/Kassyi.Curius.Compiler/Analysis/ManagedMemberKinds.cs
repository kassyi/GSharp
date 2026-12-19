namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>The members of a user struct that the managed path copies into a holder class beside the struct (#1073).</summary>
internal enum ManagedMemberKind
{
    /// <summary>A member that the managed path calls as the user wrote it.</summary>
    None,

    /// <summary>
    /// The <c>Dispose</c> that a <c>using</c> runs: a parameterless instance <c>void</c> method of a struct, also the
    /// explicit implementation of <see cref="IDisposable.Dispose"/>, with or without <c>[GpuDeviceFunction]</c> (the
    /// <c>using</c> calls the user's method, never the managed version of a device function).
    /// </summary>
    Dispose
}

/// <summary>How much the managed path needs the copy of a member.</summary>
internal enum ManagedCopyNeed
{
    /// <summary>The user's member runs correctly on the managed path.</summary>
    None,

    /// <summary>
    /// The copy only changes a corner (an integer division of the minimum by -1): the user's member still runs when the
    /// copy cannot be written, and nothing is reported.
    /// </summary>
    Improves,

    /// <summary>
    /// The user's member fails or gives another value on the managed path (an operator macro, a float or double
    /// StackLinq Sum, Gpu.InlinePtx): a copy that cannot be written makes the kernel unavailable there (CURI0134).
    /// </summary>
    Required
}

/// <summary>Which members of a user struct get a copy, by kind.</summary>
/// <remarks>
/// [WHY] A kind is listed only by the change that writes its copy and its call sites: a kind returned without a copy
/// would be judged unwritable and make kernels unavailable.
/// </remarks>
internal static class ManagedMemberKinds
{
    /// <summary>The kind of copy that <paramref name="method"/> gets, or <see cref="ManagedMemberKind.None"/>.</summary>
    public static ManagedMemberKind Classify(IMethodSymbol method)
    {
        if (method is
            {
                IsStatic: false,
                ReturnsVoid: true,
                Parameters.Length: 0,
                IsGenericMethod: false,
                ContainingType.TypeKind: TypeKind.Struct,
                MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation
            })
        {
            var name = method.MethodKind == MethodKind.ExplicitInterfaceImplementation
                ? method.ExplicitInterfaceImplementations.AsStackEnumerable().FirstOrDefault()?.Name
                : method.Name;
            if (name == nameof(IDisposable.Dispose))
            {
                return ManagedMemberKind.Dispose;
            }
        }

        return ManagedMemberKind.None;
    }
}
