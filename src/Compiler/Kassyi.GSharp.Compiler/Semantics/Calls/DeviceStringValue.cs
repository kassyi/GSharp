namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>How device code makes the value of a string expression.</summary>
internal enum DeviceStringKind : byte
{
    /// <summary>The device cannot make this value (a concatenation, a call result, an interpolation of a variable).</summary>
    Unsupported,

    /// <summary>A constant: a literal, a <c>const</c>, <c>nameof</c>, an interpolation of constants, a caller-info value.</summary>
    Constant,

    /// <summary><c>null</c> or <c>default</c>.</summary>
    Null,

    /// <summary>A string parameter of the method (or a <c>ref</c> or <c>in</c> one).</summary>
    Parameter,

    /// <summary>A <c>?:</c> whose branches the device can make.</summary>
    Conditional,

    /// <summary>A <c>??</c> whose left operand is a constant, <c>null</c> or a parameter and whose right the device can make.</summary>
    Coalesce
}

/// <summary>
/// Which string expressions device code can hold, as a view of UTF-16 code units: a constant, <c>null</c>, a string
/// parameter of the enclosing device function, and a <c>?:</c> or <c>??</c> of those. Anything else (<c>"n" + x</c>,
/// <c>x.ToString()</c>, <c>$"{x}"</c>) has no value on the device and is GSH0002 where it is passed or compared.
/// </summary>
internal static class DeviceStringValue
{
    /// <summary>How device code makes the value of <paramref name="expression"/>.</summary>
    public static DeviceStringKind GetKind(ExpressionSyntax expression, SemanticModel model)
    {
        if (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            return GetKind(parenthesized.Expression, model);
        }

        if (model.GetSafeConstantValue(expression) is { HasValue: true } constant)
        {
            return constant.Value is string ? DeviceStringKind.Constant : DeviceStringKind.Null;
        }

        switch (expression)
        {
            case ConditionalExpressionSyntax conditional:
                return IsSupported(conditional.WhenTrue, model) && IsSupported(conditional.WhenFalse, model)
                    ? DeviceStringKind.Conditional
                    : DeviceStringKind.Unsupported;
            // The left operand is read twice (x.data != nullptr ? x : y), so it is a value that has no effect
            case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                return GetKind(coalesce.Left, model) is DeviceStringKind.Constant or DeviceStringKind.Null or
                           DeviceStringKind.Parameter &&
                       IsSupported(coalesce.Right, model)
                    ? DeviceStringKind.Coalesce
                    : DeviceStringKind.Unsupported;
            default:
                return model.GetSymbol(expression) is IParameterSymbol { Type.SpecialType: SpecialType.System_String }
                    ? DeviceStringKind.Parameter
                    : DeviceStringKind.Unsupported;
        }
    }

    /// <summary>Whether device code can make the value of <paramref name="expression"/>.</summary>
    public static bool IsSupported(ExpressionSyntax expression, SemanticModel model) =>
        GetKind(expression, model) != DeviceStringKind.Unsupported;

    /// <summary>
    /// The constant string of <paramref name="expression"/> when it is one; <see langword="null"/> for the
    /// <c>null</c> constant and for an expression that is not a constant.
    /// </summary>
    public static string? GetConstantText(ExpressionSyntax expression, SemanticModel model) =>
        model.GetSafeConstantValue(expression) is { HasValue: true, Value: string text } ? text : null;
}
