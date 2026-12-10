using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>
/// Spells an <see cref="IrSequence"/> as the syntax route spells the form it came from: an immediately invoked lambda
/// that declares the temporaries in order and returns the value over them.
/// </summary>
/// <remarks>
/// <c>([&amp;]() {</c>, one line per temporary (<c>auto __gsharp_seq_0 = &lt;initializer&gt;;</c>, <c>auto&amp;&amp;</c>
/// for a reference, the C++ type for a temporary that holds a converted value), then
/// <c>return &lt;value&gt;;</c> and <c>}())</c>. The names are those of <see cref="IrCppNames"/>, which numbers them as
/// the syntax route counts them.
/// </remarks>
internal static class IrCppSequenceWriter
{
    /// <summary>Writes <paramref name="sequence"/>, without the parentheses of the source around it.</summary>
    /// <exception cref="InvalidOperationException">The sequence holds a form the writer does not spell.</exception>
    public static void Write(IrSequence sequence, in IrCppContext context)
    {
        IrCppSequenceSites.Plan(sequence, in context);
        var writer = context.Environment.Writer;
        using (writer.ImmediatelyInvokedLambda())
        {
            foreach (var statement in sequence.SideEffects)
            {
                WriteTemporary(statement, in context);
            }

            writer.Append("return ");
            IrCppExpressionWriter.Write(sequence.Value, in context);
            writer.AppendLine(";");
        }
    }

    // <type> <name> = <initializer>; with auto&& for a reference, auto for a type taken from the initializer
    private static void WriteTemporary(IrStatement statement, in IrCppContext context)
    {
        if (statement is not IrLocalDeclaration { Initializer: { } initializer } declaration)
        {
            throw new InvalidOperationException("A statement of a sequence is a declaration with an initializer.");
        }

        var environment = context.Environment;
        var variable = declaration.Variable;
        if (variable.RefKind != RefKind.None)
        {
            environment.Writer.Append("auto&&");
        }
        else if (declaration.DeducesType)
        {
            environment.Writer.Append("auto");
        }
        else
        {
            environment.AppendType(variable.Type);
        }

        environment.Writer.Append(' ').Append(context.Names[variable]).Append(" = ");
        IrCppExpressionWriter.Write(initializer, in context);
        environment.Writer.AppendLine(";");
    }
}
