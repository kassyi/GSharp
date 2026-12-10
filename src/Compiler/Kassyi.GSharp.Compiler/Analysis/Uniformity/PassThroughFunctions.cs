using static Kassyi.GSharp.Compiler.Analysis.MemoryOperations;

namespace Kassyi.GSharp.Compiler.Analysis;

/// <summary>
/// Whether a function without a body to analyze cannot store memory into a variable of its caller, so that it keeps
/// the fields of the caller attached (<see cref="FieldAttachment"/>).
/// </summary>
internal static class PassThroughFunctions
{
    // A function without a body to analyze (Gpu.NotNull, a constructor or member of Span<T>) keeps the fields attached
    // when it cannot store memory into a variable of the caller: no receiver it may write that holds memory, memory
    // taken only by value as an array, span or SharedMemory<T> of elements without memory (a returned one refers to
    // the memory of its arguments, MemoryRecording.Hold), and no struct or reference that holds memory returned
    public static bool IsPassThrough(MemoryHoldingTypes types, IMethodSymbol method)
    {
        var receiverKept = method.IsStatic || method.MethodKind == MethodKind.Constructor ||
            (method.ReducedFrom is { } extension
                ? IsValueKept(types, extension.Parameters[0].RefKind, method.ReceiverType)
                : method.ContainingType is { IsValueType: true, TypeKind: not TypeKind.Interface } type &&
                  (method.IsReadOnly || !types.HoldsMemory(type)));
        if (!receiverKept || !IsValueKept(types, RefKind.None, method.ReturnType) ||
            (method.RefKind != RefKind.None && types.HoldsMemory(method.ReturnType)))
        {
            return false;
        }

        foreach (var parameter in method.Parameters)
        {
            if (!IsValueKept(types, parameter.RefKind, parameter.Type))
            {
                return false;
            }
        }

        return true;
    }

    // A value of type passed with refKind that cannot carry memory into a variable of the caller
    private static bool IsValueKept(MemoryHoldingTypes types, RefKind refKind, ITypeSymbol? type)
    {
        if (!types.HoldsMemory(type))
        {
            return true;
        }

        if (refKind is not (RefKind.None or RefKind.In or RefKind.RefReadOnlyParameter))
        {
            return false;
        }

        var element = type switch
        {
            IArrayTypeSymbol array => array.ElementType,
            INamedTypeSymbol { TypeArguments: [var argument] } named when IsMemoryType(named) => argument,
            _ => null
        };
        return element is not null && !types.HoldsMemory(element);
    }
}
