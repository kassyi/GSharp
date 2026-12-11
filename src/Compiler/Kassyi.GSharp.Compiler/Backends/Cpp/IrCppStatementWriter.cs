using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Compiler.Backends.Cpp;

/// <summary>Spells the IR statements as C++ in the dense form of the syntax route.</summary>
internal static class IrCppStatementWriter
{
    /// <summary>Writes each of <paramref name="statements"/> followed by a line break.</summary>
    public static void WriteStatements(ImmutableArray<IrStatement> statements, in IrCppContext context)
    {
        foreach (var statement in statements)
        {
            Write(statement, in context);
            context.Environment.Writer.AppendLine();
        }
    }

    /// <summary>Writes <paramref name="statement"/>, without the line break after it.</summary>
    /// <exception cref="InvalidOperationException">The statement is one the writer does not spell.</exception>
    public static void Write(IrStatement statement, in IrCppContext context)
    {
        switch (statement)
        {
            case IrLocalDeclaration declaration:
                WriteDeclaration(declaration, in context);
                break;
            case IrExpressionStatement expression:
                IrCppExpressionWriter.Write(expression.Expression, in context);
                context.Environment.Writer.Append(';');
                break;
            case IrIf conditional:
                WriteIf(conditional, in context);
                break;
            case IrWhile loop:
                WriteWhile(loop, in context);
                break;
            case IrBlock block:
                WriteNestedBlock(block, in context);
                break;
            case IrReturn jump:
                WriteReturn(jump, in context);
                break;
            case IrOpaqueStatement:
                throw new InvalidOperationException("An opaque statement stops the body before the writer.");
            default:
                throw new InvalidOperationException(
                    $"The writer does not spell the statement at offset {statement.Source.Start}.");
        }
    }

    // <type> <name> = <initializer>;  with auto for a deduced type, registering the struct it names
    private static void WriteDeclaration(IrLocalDeclaration declaration, in IrCppContext context)
    {
        var environment = context.Environment;
        var variable = declaration.Variable;
        if (declaration.DeducesType)
        {
            environment.RegisterUsedType(variable.Type);
            environment.Writer.Append("auto");
        }
        else
        {
            environment.AppendType(variable.Type);
        }

        environment.Writer.Append(' ').Append(context.Names[variable]);
        if (declaration.Initializer is { } initializer)
        {
            environment.Writer.Append(" = ");
            IrCppExpressionWriter.Write(initializer, in context);
        }

        environment.Writer.Append(';');
    }

    // if (<condition>) { <then> } else { <else> }  with braces around each branch
    private static void WriteIf(IrIf conditional, in IrCppContext context)
    {
        WriteCondition("if", conditional.Condition, in context);
        WriteBranch(conditional.Then, in context);
        if (conditional.Else is { } otherwise)
        {
            context.Environment.Writer.AppendLine("else");
            WriteBranch(otherwise, in context);
        }
    }

    // while (<condition>) { <body> }
    private static void WriteWhile(IrWhile loop, in IrCppContext context)
    {
        WriteCondition("while", loop.Condition, in context);
        WriteBranch(loop.Body, in context);
    }

    private static void WriteCondition(string keyword, IrExpression condition, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        writer.Append(keyword);
        using (writer.Parentheses())
        {
            IrCppExpressionWriter.Write(condition, in context);
        }

        writer.AppendLine();
    }

    // { <statements> }: a block gives its statements, any other statement is one of its own
    private static void WriteBranch(IrStatement branch, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        using (writer.Scope())
        {
            if (branch is IrBlock block)
            {
                WriteStatements(block.Statements, in context);
                return;
            }

            Write(branch, in context);
            writer.AppendLine();
        }
    }

    // A block inside a list of statements has no braces of its own: its locals are in the scope of the list
    private static void WriteNestedBlock(IrBlock block, in IrCppContext context)
    {
        if (block.Source.Synthesized)
        {
            throw new InvalidOperationException("A synthesized block holds the declarators of one statement.");
        }

        WriteStatements(block.Statements, in context);
    }

    // return; or return <value>;
    private static void WriteReturn(IrReturn jump, in IrCppContext context)
    {
        switch (context.ReturnForm)
        {
            case IrCppReturnForm.DeviceFunction:
                WriteDeviceFunctionReturn(jump, in context);
                break;
            case IrCppReturnForm.KernelVoid:
                if (jump.Value is not null)
                {
                    throw new InvalidOperationException("A kernel without a result returns no value.");
                }

                context.Environment.Writer.Append("return;");
                break;
            case IrCppReturnForm.KernelResultBuffer:
                WriteKernelResultBufferReturn(jump, in context);
                break;
            default:
                throw new InvalidOperationException($"The writer does not spell a return of {context.ReturnForm}.");
        }
    }

    // <result buffer>[<global thread index>] = <value>;  then return;
    private static void WriteKernelResultBufferReturn(IrReturn jump, in IrCppContext context)
    {
        if (jump.Value is not { } value)
        {
            throw new InvalidOperationException("A kernel with a result returns a value.");
        }

        var writer = context.Environment.Writer;
        writer.Append(GSharpInternalNames.ReturnValue.Buffer);
        using (writer.Brackets())
        {
            writer.Append(GSharpInternalNames.ReturnValue.GlobalThreadIndex);
        }

        writer.Append(" = ");
        IrCppExpressionWriter.Write(value, in context);
        writer.AppendLine(";");
        writer.Append("return;");
    }

    private static void WriteDeviceFunctionReturn(IrReturn jump, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        if (jump.Value is not { } value)
        {
            writer.Append("return;");
            return;
        }

        writer.Append("return ");
        IrCppExpressionWriter.Write(value, in context);
        writer.Append(';');
    }
}
