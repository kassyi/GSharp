using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// Writes the first statement of a function that can call itself (<see cref="RecursionCycles"/>):
/// <c>__gsharp_ensure_stack(&lt;site&gt;);</c>. The CPU preludes compare the stack pointer with the low end of the stack
/// of the GPU thread and fail with <c>InsufficientExecutionStackException</c> from the place of the function, where C#
/// fails with <c>StackOverflowException</c>; the CUDA prelude has no instruction for it.
/// </summary>
internal static class RecursionStackCheck
{
    /// <summary>The message of the failure, the one <c>GSharpErrorMapper</c> gives <c>InsufficientExecutionStack</c>.</summary>
    public const string Message = "Insufficient stack to continue executing the program.";

    /// <summary>The trap kind of the error site, apart from the other sites at the same place.</summary>
    public const string TrapKind = "StackExhausted";

    /// <summary>
    /// Writes the check at the start of <paramref name="plan"/>'s body when its method can call itself. A kernel is never
    /// called by device code and has none.
    /// </summary>
    public static void WritePrologue(in MethodEmissionPlan plan, ref TranspileContext context)
    {
        if (plan.Kind != MethodEmissionKind.Kernel && plan.Symbol is { } symbol)
        {
            WriteForMember(symbol, plan.Declaration, plan.Declaration.Identifier, ref context);
        }
    }

    /// <summary>
    /// The function whose body <see cref="TryWrite"/> may start with the check: <paramref name="Member"/> is the method
    /// that can call itself, <paramref name="Declaration"/> the declaration that places the failure, and
    /// <paramref name="Identifier"/> the token that names it.
    /// </summary>
    public readonly record struct Entry(IMethodSymbol Member, SyntaxNode Declaration, SyntaxToken Identifier);

    /// <summary>
    /// Writes the check when the function of <paramref name="entry"/> can call itself, and returns whether it did.
    /// </summary>
    public static bool TryWrite(Entry entry, ref TranspileContext context)
    {
        if (!Needs(entry, ref context))
        {
            return false;
        }

        Write(entry.Declaration, entry.Identifier, ref context);
        return true;
    }

    /// <summary>
    /// Whether the function of <paramref name="entry"/> can call itself, so that its body starts with the check.
    /// </summary>
    public static bool Needs(Entry entry, ref TranspileContext context) =>
        RecursionCycles.IsRecursive(entry.Member, context.Query.SemanticModel.Compilation);

    /// <summary>
    /// Writes the check at the start of the body of <paramref name="member"/> (a struct constructor) when it can call
    /// itself.
    /// </summary>
    public static void WriteForMember(IMethodSymbol member, SyntaxNode declaration, SyntaxToken identifier,
        ref TranspileContext context)
    {
        if (RecursionCycles.IsRecursive(member, context.Query.SemanticModel.Compilation))
        {
            Write(declaration, identifier, ref context);
        }
    }

    /// <summary>
    /// Writes the check at the start of the implementation of <paramref name="function"/>, a local function of a
    /// recursive group (the groups that are written as implementations are the recursive ones).
    /// </summary>
    public static void WriteForLocalFunction(LocalFunctionStatementSyntax function, ref TranspileContext context) =>
        Write(function, function.Identifier, ref context);

    /// <summary>
    /// The place of a failure of the function declared by <paramref name="declaration"/>: the identifier that names it,
    /// or, for a closed copy of a generic declaration, the place of the user's declaration that the report maps it to.
    /// </summary>
    public static Location GetPlace(SemanticModel model, SyntaxNode declaration, SyntaxToken identifier)
    {
        var location = model.GetReportLocation(declaration);
        return location.SourceTree == declaration.SyntaxTree && location.SourceSpan == declaration.Span
            ? identifier.GetLocation()
            : location;
    }

    // __gsharp_ensure_stack(<site>u);
    private static void Write(SyntaxNode declaration, SyntaxToken identifier, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var location = GetPlace(model, declaration, identifier);
        ErrorSiteArgument site;
        if ((context.Emitter.ErrorSites ?? context.Emitter.ThrowSites) is { } table)
        {
            var memberName = ErrorSiteTable.GetSourceMemberName(declaration, model) ??
                             context.Emitter.CurrentMemberName ?? "";
            site = ErrorSiteArgument.FromSiteId(table.Register(location, memberName, Message, TrapKind));
        }
        else
        {
            site = ErrorSiteArgument.FromMessage($"{Message} at {SourcePlace.Format(location)}");
        }

        var writer = context.Emitter.Writer;
        writer.Append($"{GSharpInternalNames.Prelude.EnsureStack}(");
        if (site.SiteId != 0u)
        {
            writer.Append($"{site.SiteId}u");
        }
        else
        {
            CppStringLiteral.Append(writer, site.Message);
        }

        writer.AppendLine(");");
    }
}
