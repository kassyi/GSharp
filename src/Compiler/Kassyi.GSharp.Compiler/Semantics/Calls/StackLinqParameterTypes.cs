using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// The parameters of a device function whose type is a StackLinq query, or on CUDA a delegate. The C++ type of such a
/// query is a template instance of the prelude (<c>ArrayEnumerator&lt;T&gt;</c>, <c>WhereEnumerator&lt;TSource,
/// TPredicate&gt;</c> with a lambda for <c>TPredicate</c>) that has no name to write, and a delegate on CUDA is the
/// closure type of its lambda or a function pointer, so the device function is a template with one type parameter per
/// such parameter, and a call deduces them.
/// </summary>
internal static class StackLinqParameterTypes
{
    /// <summary>
    /// Whether <paramref name="parameter"/> is a parameter of a device function (not a kernel) whose type is a StackLinq
    /// query, or a delegate on a dialect that writes it as <c>auto</c> (<see cref="CppTypeWriter.IsSpelledAsAuto"/>).
    /// </summary>
    public static bool IsTemplated(IParameterSymbol parameter, ITranspilerDialect dialect) =>
        parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Ordinary } method &&
        !method.HasAttribute(KnownAttributes.GpuKernel) &&
        (StackLinqSymbols.IsStackLinqType(parameter.Type) || CppTypeWriter.IsSpelledAsAuto(dialect, parameter.Type));

    /// <summary>
    /// Whether <paramref name="parameter"/> is a StackLinq query parameter of a local function, which is a C++ lambda:
    /// it takes the query as <c>auto</c>, as the lambda of a StackLinq stage does.
    /// </summary>
    public static bool IsLocalFunctionParameter(IParameterSymbol parameter) =>
        parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction } &&
        StackLinqSymbols.IsStackLinqType(parameter.Type);

    /// <summary>
    /// The name of the C++ type parameter of <paramref name="parameter"/>, <c>__gsharp_tq_&lt;n&gt;</c> with <c>n</c>
    /// counting the StackLinq parameters of the method from 0.
    /// </summary>
    public static string GetTypeParameterName(IParameterSymbol parameter, ITranspilerDialect dialect)
    {
        var index = 0;
        if (parameter.ContainingSymbol is IMethodSymbol method)
        {
            foreach (var other in method.Parameters)
            {
                if (SymbolEqualityComparer.Default.Equals(other, parameter))
                {
                    break;
                }

                if (IsTemplated(other, dialect))
                {
                    index++;
                }
            }
        }

        return GSharpInternalNames.StackLinq.ParameterTypePrefix + index;
    }

    /// <summary>The names of the C++ type parameters of <paramref name="method"/>, in parameter order.</summary>
    public static ImmutableArray<string> GetTypeParameterNames(IMethodSymbol method, ITranspilerDialect dialect)
    {
        var names = ImmutableArray.CreateBuilder<string>();
        foreach (var parameter in method.Parameters)
        {
            if (IsTemplated(parameter, dialect))
            {
                names.Add(GetTypeParameterName(parameter, dialect));
            }
        }

        return names.ToImmutable();
    }
}
