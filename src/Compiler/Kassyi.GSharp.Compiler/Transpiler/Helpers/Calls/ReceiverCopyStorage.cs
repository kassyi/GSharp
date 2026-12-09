using Kassyi.GSharp.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Calls;

/// <summary>
/// The copy of a readonly receiver that a <c>ref</c> getter marked <c>[UnscopedRef]</c> is called on. The getter
/// returns a reference to a field of the receiver, and C# keeps the copy it makes (<c>in</c> parameter, readonly
/// field) alive for the rest of the method, so a <c>ref</c> local or a bound location may use the reference later. A
/// C++ temporary <c>T(receiver)</c> dies at the end of its full expression, so the statement prelude declares
/// <c>T __gsharp_receiver_copy_&lt;n&gt;{};</c> (it lives as long as the block that holds the statement) and the
/// access is written <c>(__gsharp_receiver_copy_&lt;n&gt; = T(receiver)).P()</c>, which makes the copy where C#
/// makes it.
/// </summary>
/// <remarks>
/// Another getter on a readonly receiver is called on a temporary: its result does not point into the copy.
/// </remarks>
internal static class ReceiverCopyStorage
{
    // Only this helper spells the variable names
    private const string StoragePrefix = "__gsharp_receiver_copy_";

    /// <summary>The GSH0003 text for such an access where no statement declares its copy.</summary>
    public const string NoStatement = "ref getter of a readonly receiver outside a statement that can declare its copy";

    /// <summary>Declares the copy of <paramref name="node"/> when it is such an access.</summary>
    public static void DeclareStorage(SyntaxNode node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        // A property is never invoked, and the name of a member access belongs to the access; a bare name reaches a
        // getter only through the implicit this of a struct member
        INamedTypeSymbol? copyType;
        switch (node)
        {
            case MemberAccessExpressionSyntax { Parent: not InvocationExpressionSyntax } access:
                copyType = PlanCopy(access, model.GetSymbol(access.Name) ?? model.GetSymbol(access), ref context);
                break;
            case IdentifierNameSyntax { Parent: not MemberAccessExpressionSyntax } name
                when context.Emitter.CurrentStructType is not null:
                copyType = PlanCopy(name, model.GetSymbol(name), ref context);
                break;
            default:
                return;
        }

        if (copyType is null)
        {
            return;
        }

        var number = context.Emitter.Counters.ReceiverCopy++;
        context.Emitter.ReceiverCopies[node] = number;
        StructOrdering.RegisterUsedStructIfApplicable(copyType, ref context);
        context.Emitter.Dialect.AppendType(ref context, copyType);
        context.Emitter.Writer.AppendLine($" {StoragePrefix}{number}{{}};");
    }

    /// <summary>
    /// Writes <c>(__gsharp_receiver_copy_&lt;n&gt; = </c> when the copy of <paramref name="node"/> has a variable, so
    /// that the caller writes the copy (<c>T(receiver)</c>) and <see cref="End"/> closes it. Returns
    /// <see langword="false"/> and writes nothing for a getter whose result does not point into the copy; for a <c>ref</c> getter that returns a
    /// reference into the receiver and has no variable, reports GSH0003.
    /// </summary>
    public static bool Begin(SyntaxNode node, ISymbol? symbol, ref TranspileContext context)
    {
        if (symbol is not IPropertySymbol property || !PropertyAccessorCall.ReturnsReceiverMemory(property))
        {
            return false;
        }

        if (!context.Emitter.ReceiverCopies.TryGetValue(node, out var number))
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, node, NoStatement);
            return false;
        }

        context.Emitter.Writer.Append($"({StoragePrefix}{number} = ");
        return true;
    }

    /// <summary>Closes the assignment that <see cref="Begin"/> opened, when it did.</summary>
    public static void End(bool begun, ref TranspileContext context) =>
        context.Emitter.Writer.AppendIf(begun, ")");

    private static INamedTypeSymbol? PlanCopy(SyntaxNode node, ISymbol? symbol, ref TranspileContext context) =>
        symbol is IPropertySymbol property && PropertyAccessorCall.ReturnsReceiverMemory(property)
            ? PropertyAccessorCallEmitter.PlanCopyType(node, symbol, ref context)
            : null;
}
