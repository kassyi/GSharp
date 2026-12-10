using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Symbol-level predicates for built-in methods handled by dedicated invocation lowering/emission rules rather than
/// dialect intrinsic mapping.
/// </summary>
internal static class InvocationRuleClaims
{
    /// <summary>Whether <paramref name="symbol"/> is one of the signed integer overloads of <c>Math.Abs</c>.</summary>
    public static bool ClaimsMathAbs(IMethodSymbol symbol) =>
        symbol is
        {
            Name: "Abs",
            Parameters: [{ Type.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 or
                SpecialType.System_Int16 or SpecialType.System_SByte or SpecialType.System_IntPtr }]
        } &&
        symbol.ContainingType is { Name: "Math", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

    /// <summary>
    /// Whether <paramref name="symbol"/> is <c>Math.DivRem(int, int, out int)</c> or <c>Math.DivRem(long, long, out
    /// long)</c>. The tuple overloads wait for tuple expressions in device code and are not claimed.
    /// </summary>
    public static bool ClaimsMathDivRem(IMethodSymbol symbol) =>
        symbol is
        {
            Name: "DivRem",
            ReturnType.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64,
            Parameters:
            [
                { Type.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 },
                { Type.SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 },
                { RefKind: RefKind.Out }
            ]
        } &&
        symbol.ContainingType is { Name: "Math", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

    /// <summary>
    /// The dividend (parameter 0) and the divisor (parameter 1) of a <c>Math.DivRem</c> call that
    /// <see cref="ClaimsMathDivRem"/> accepts. <c>IInvocationOperation.Arguments</c> lists the arguments in the order
    /// they are written, so <c>Math.DivRem(b: d, a: 7, out r)</c> has the divisor first; the parameter ordinal says
    /// which one each argument is.
    /// </summary>
    /// <returns>The two operands, or null when the call has no argument for one of them.</returns>
    public static (IOperation Dividend, IOperation Divisor)? GetMathDivRemOperands(IInvocationOperation call)
    {
        IOperation? dividend = null;
        IOperation? divisor = null;
        foreach (var argument in call.Arguments)
        {
            switch (argument.Parameter?.Ordinal)
            {
                case 0:
                    dividend = argument.Value;
                    break;
                case 1:
                    divisor = argument.Value;
                    break;
            }
        }

        return dividend is not null && divisor is not null ? (dividend, divisor) : null;
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> is <c>Math.Sign</c>, <c>MathF.Sign</c>, <c>float.Sign</c> or <c>double.Sign</c>
    /// of a <c>float</c> or <c>double</c>, which throws <see cref="ArithmeticException"/> for NaN.
    /// </summary>
    public static bool ClaimsMathSignFloat(IMethodSymbol symbol) =>
        symbol is
        {
            Name: "Sign",
            IsStatic: true,
            Parameters: [{ Type.SpecialType: SpecialType.System_Single or SpecialType.System_Double }]
        } &&
        symbol.ContainingType is
        {
            Name: "Math" or "MathF" or "Single" or "Double",
            ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
        };

    /// <summary>Whether <paramref name="symbol"/> is <c>string.IsNullOrEmpty(string)</c>.</summary>
    public static bool ClaimsStringIsNullOrEmpty(IMethodSymbol symbol) =>
        symbol is
        {
            Name: nameof(string.IsNullOrEmpty),
            IsStatic: true,
            ContainingType.SpecialType: SpecialType.System_String,
            Parameters: [{ Type.SpecialType: SpecialType.System_String }]
        };

    /// <summary>
    /// Whether a call of <paramref name="symbol"/> (with <paramref name="isMemberAccessCall"/> indicating member-access
    /// syntax) is a call of <c>GetValueOrDefault</c> on <c>Nullable&lt;T&gt;</c>.
    /// </summary>
    public static bool ClaimsNullableGetValueOrDefault(IMethodSymbol symbol, bool isMemberAccessCall) =>
        symbol is { Name: "GetValueOrDefault", ContainingType.OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } &&
        isMemberAccessCall;
}
