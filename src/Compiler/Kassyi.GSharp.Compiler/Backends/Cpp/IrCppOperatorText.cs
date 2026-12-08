using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>The C++ spelling of the operators of the IR, which hold the kind of an operator, not its token.</summary>
internal static class IrCppOperatorText
{
    /// <summary>Whether C++ has an operator for <paramref name="kind"/>, and its spelling.</summary>
    public static bool TryOf(BinaryOperatorKind kind, out string text)
    {
        text = Spell(kind);
        return text.Length != 0;
    }

    /// <summary>Whether C++ has an operator for <paramref name="kind"/>, and its spelling.</summary>
    public static bool TryOf(UnaryOperatorKind kind, out string text)
    {
        text = Spell(kind);
        return text.Length != 0;
    }

    /// <summary>The C++ operator of <paramref name="kind"/>.</summary>
    /// <exception cref="InvalidOperationException">C++ has no operator of that kind.</exception>
    public static string Of(BinaryOperatorKind kind) => Spell(kind) is { Length: > 0 } text
        ? text
        : throw new InvalidOperationException($"C++ has no operator for the binary operator {kind}.");

    /// <summary>The C++ operator of <paramref name="kind"/>.</summary>
    /// <exception cref="InvalidOperationException">C++ has no operator of that kind.</exception>
    public static string Of(UnaryOperatorKind kind) => Spell(kind) is { Length: > 0 } text
        ? text
        : throw new InvalidOperationException($"C++ has no operator for the unary operator {kind}.");

    // The empty text is no operator
    private static string Spell(BinaryOperatorKind kind) => kind switch
    {
        BinaryOperatorKind.Add => "+",
        BinaryOperatorKind.Subtract => "-",
        BinaryOperatorKind.Multiply => "*",
        BinaryOperatorKind.Divide => "/",
        BinaryOperatorKind.Remainder => "%",
        BinaryOperatorKind.LeftShift => "<<",
        BinaryOperatorKind.RightShift => ">>",
        BinaryOperatorKind.And => "&",
        BinaryOperatorKind.Or => "|",
        BinaryOperatorKind.ExclusiveOr => "^",
        BinaryOperatorKind.Equals => "==",
        BinaryOperatorKind.NotEquals => "!=",
        BinaryOperatorKind.LessThan => "<",
        BinaryOperatorKind.LessThanOrEqual => "<=",
        BinaryOperatorKind.GreaterThan => ">",
        BinaryOperatorKind.GreaterThanOrEqual => ">=",
        BinaryOperatorKind.ConditionalAnd => "&&",
        BinaryOperatorKind.ConditionalOr => "||",
        _ => ""
    };

    private static string Spell(UnaryOperatorKind kind) => kind switch
    {
        UnaryOperatorKind.Plus => "+",
        UnaryOperatorKind.Minus => "-",
        UnaryOperatorKind.BitwiseNegation => "~",
        UnaryOperatorKind.Not => "!",
        _ => ""
    };
}
