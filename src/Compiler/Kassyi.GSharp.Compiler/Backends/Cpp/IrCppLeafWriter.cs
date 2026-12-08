using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>Spells the leaves of an expression: constants and the names of variables.</summary>
internal static class IrCppLeafWriter
{
    /// <summary>
    /// Writes <paramref name="constant"/>: the empty view of an array or the zero value of the type for null, the
    /// numeric literal as written, or the constant formatted for the type C# gives it where it is used.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The constant has no literal and no origin (a constant <see langword="default"/> or <see langword="sizeof"/>),
    /// which the support rows leave to the syntax route.
    /// </exception>
    public static void WriteConstant(IrConstant constant, in IrCppContext context)
    {
        var environment = context.Environment;
        if (constant.Value is not { } value)
        {
            WriteNull(constant, in context);
            return;
        }

        // A character literal is the code unit it names whatever the place that uses it converts it to
        if (constant.LiteralText is not null && value is char character)
        {
            environment.Writer.Append(ConstexprLiteral.FormatCppChar(character));
            return;
        }

        if (constant.LiteralText is { } text && CppLiteralWriter.GetLiteralType(value) is var literalType &&
            literalType != SpecialType.None)
        {
            CppLiteralWriter.AppendNumeric(text, literalType, environment.Writer);
            return;
        }

        if (constant is { LiteralText: null, Origin: null })
        {
            throw new InvalidOperationException("A constant without a literal or an origin is not written by value.");
        }

        environment.Writer.Append(ConstexprLiteral.FormatCppConstant(constant.Decided.TypeAtUse, value));
    }

    // The IR holds null, default and default(T) as one constant, so the spelling comes from the type alone: the empty
    // view <type>() for an array or a span, the zero value __gsharp_type<type>() for any other type. Parentheses, not
    // braces: a braced zero value of a type with a user-provided constructor is folded away by nvcc
    private static void WriteNull(IrConstant constant, in IrCppContext context)
    {
        var environment = context.Environment;
        var isView = constant.Type.IsArrayLikeType();
        if (!isView)
        {
            environment.Writer.Append(GSharpInternalNames.Prelude.TypedValue).Append('<');
        }

        environment.AppendType(constant.Type);
        environment.Writer.Append(isView ? "()" : ">()");
    }

    /// <summary>
    /// Writes the C++ name the plan of names gives the variable of <paramref name="reference"/>, dereferenced in
    /// parentheses when it is a parameter passed by reference (a C++ pointer).
    /// </summary>
    /// <exception cref="InvalidOperationException">The plan has no name for the variable.</exception>
    public static void WriteVariable(IrVariableReference reference, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        var name = context.Names[reference.Variable];
        if (reference.Variable is not { Kind: IrVariableKind.Parameter, RefKind: not RefKind.None })
        {
            writer.Append(name);
            return;
        }

        using (writer.Parentheses())
        {
            writer.Append('*').Append(name);
        }
    }
}
