namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// The intrinsics that <see cref="DeviceFunctionEffects"/> classifies by name: those that write memory, and the pure
/// math and views.
/// </summary>
internal static class DeviceIntrinsicEffects
{
    // The atomics, asynchronous copies, inline PTX, barriers, fences and warp operations
#pragma warning disable HNT0003 // The warp type is checked with its namespace
    internal static bool IsMemoryIntrinsic(IMethodSymbol method) =>
        method.Name.StartsWith("Atomic", StringComparison.Ordinal) ||
        method.Name.StartsWith(TypeConstants.GpuMacros.CopyAsync, StringComparison.Ordinal) ||
        method.Name.StartsWith(TypeConstants.GpuMacros.InlinePtx, StringComparison.Ordinal) ||
        method.Name.StartsWith("Sync", StringComparison.Ordinal) ||
        method.Name.StartsWith("Fence", StringComparison.Ordinal) ||
        (method.ContainingType is { Name: TypeConstants.WarpType } warp && warp.ContainingNamespace.IsCoreNamespace());
#pragma warning restore HNT0003

    /// <summary>
    /// Whether <paramref name="method"/> is a Core <c>Gpu</c> reduction (<c>ReductionAdd</c>): an atomic without a result,
    /// which <see cref="IsMemoryIntrinsic"/> does not match by name.
    /// </summary>
#pragma warning disable HNT0003 // The Gpu type is checked with its namespace
    internal static bool IsReductionIntrinsic(IMethodSymbol method) =>
        method.ContainingType is { Name: TypeConstants.GpuType, ContainingType: null } gpu &&
        gpu.ContainingNamespace.IsCoreNamespace() &&
        method.Name.StartsWith("Reduction", StringComparison.Ordinal);
#pragma warning restore HNT0003

    /// <summary>
    /// Whether <paramref name="method"/> is a Core <c>Gpu</c> intrinsic that needs the address of the variable it is given
    /// by reference itself, not the address of a copy: <c>ConvertToSharedMemory</c> (turns it into a number), every
    /// <c>CopyAsync</c> operation (the hardware writes the destination and reads the source later),
    /// <c>LoadCachedGlobal</c> and <c>StoreCachedGlobal</c> (the address must be in global memory) and every
    /// <c>MBarrier</c> operation (the barrier object lives at that address). Only a member with a reference, pointer or
    /// <c>ref struct</c> parameter can be given an address: a <c>Span&lt;T&gt;</c> made by <c>new Span&lt;T&gt;(ref x)</c>
    /// or <c>MemoryMarshal.CreateSpan(ref x, n)</c> carries the address of <c>x</c>, which is not address taking until
    /// it reaches such a member. A type parameter that <c>allows ref struct</c> counts too: inside a generic device
    /// function the callee is constructed with it, not with the span. The one caller is the address walk of
    /// SuspensionAnalysis (ReachesAddressTaking, which UnalignedReceiver asks before copying a receiver); it passes the
    /// constructed method of each invocation, so a parameter shows the type argument when one is known.
    /// </summary>
#pragma warning disable HNT0003 // The Gpu type is checked with its namespace
    internal static bool IsAddressIntrinsic(IMethodSymbol method) =>
        method.ContainingType is { Name: TypeConstants.GpuType, ContainingType: null } gpu &&
        gpu.ContainingNamespace.IsCoreNamespace() &&
        // [WHY] By prefix: a new copy or barrier member missed here would run on a copy that is gone when the hardware
        // writes it, while a member wrongly matched only keeps a call off the copy
        (method.Name.StartsWith("MBarrier", StringComparison.Ordinal) ||
         method.Name.StartsWith(TypeConstants.GpuMacros.CopyAsync, StringComparison.Ordinal) ||
         method.Name is "ConvertToSharedMemory" or "LoadCachedGlobal" or "StoreCachedGlobal") &&
        method.Parameters
            .AsStackEnumerable()
            .Any(static parameter => parameter.RefKind != RefKind.None || parameter.Type is IPointerTypeSymbol ||
                                     parameter.Type.IsRefLikeType ||
                                     parameter.Type is ITypeParameterSymbol { AllowsRefLikeType: true });
#pragma warning restore HNT0003

    // The math of System (Math, MathF, the methods of the primitive types), System.Numerics, FastMath, Gpu.NotNull
    // (which returns its argument or throws), and the constructors of value types that have no body (the vector types,
    // Nullable<T>, spans)
#pragma warning disable HNT0003 // The types are checked with their namespaces
    internal static bool IsPureIntrinsic(IMethodSymbol method)
    {
        var type = method.ContainingType;
        if (type == null)
        {
            return false;
        }

        if (method.MethodKind == MethodKind.Constructor && type.IsValueType)
        {
            return true;
        }

        if (method is { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property } &&
            SpanWriteClassifier.ClassifyProperty(property) is not (SpanPropertyKind.None or SpanPropertyKind.Unsupported))
        {
            return true;
        }

        var ns = type.ContainingNamespace;
        return (type.SpecialType != SpecialType.None && type.SpecialType != SpecialType.System_Array) ||
               SpanWriteClassifier.IsPureViewMethod(method) ||
               GpuMacroClassifier.Classify(method).Kind == GpuMacroKind.NotNull ||
               (ns.IsSystemNamespace() && type.Name is TypeConstants.MathType or TypeConstants.MathFType) ||
               (ns.IsSystemOrNumerics() && !ns.IsSystemNamespace()) ||
               (ns.IsCoreNamespace() && type.Name == FastMathType);
    }
#pragma warning restore HNT0003

    private const string FastMathType = "FastMath";
}
