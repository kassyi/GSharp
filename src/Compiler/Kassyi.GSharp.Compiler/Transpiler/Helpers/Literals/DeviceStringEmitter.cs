using Kassyi.GSharp.Compiler.Backends.Cpp;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Literals;

/// <summary>
/// Writes a C# string the device holds as a view of UTF-16 code units (<c>__gsharp_string</c>): the value of a string
/// expression that <see cref="DeviceStringValue"/> accepts, and the members of such a value (<c>Length</c>, an element,
/// <c>foreach</c>, <c>==</c> and <c>!=</c>, a null test). An expression the device cannot make is GSH0002 at the
/// expression; the C++ never receives the narrow literal or the pointer arithmetic that the text would be in C++.
/// </summary>
internal static class DeviceStringEmitter
{
    /// <summary>
    /// The argument that marks the GSH0002 of a string value the device cannot make; the message has no placeholder for
    /// it, and <c>TranspilerFailureCheck</c> reads it to see that <c>DeviceStringRule</c> reports the same failure.
    /// </summary>
    public const string UnsupportedValueArgument = "device string value";

    /// <summary>The GSH0003 text for an assignment to a string parameter, which is a read-only view.</summary>
    public const string AssignmentToParameter = "assignment to a string parameter";

    /// <summary>The GSH0003 text for a <c>ref</c>, <c>out</c> or <c>in</c> string parameter.</summary>
    public const string ReferenceParameter = "string parameter passed by reference (ref, out or in)";

    /// <summary>The GSH0003 text for a switch expression over a string.</summary>
    public const string SwitchOnString = "switch expression on a string";

    // The messages of the sites of a null string and of an index outside a string, and their trap kinds
    private const string NullMessage = "G#: a null string is read";
    private const string NullTrapKind = "StringNull";
    private const string IndexMessage = "G#: a string index is outside the string";
    private const string IndexTrapKind = "StringIndex";

    /// <summary>
    /// Whether the string argument <paramref name="node"/> of a call is the value of a string parameter of a device
    /// function (or of a delegate, whose closure or device function takes the same view) that the caller passes by value,
    /// which is written as a device string value.
    /// </summary>
    public static bool IsDeviceFunctionStringArgument(ArgumentSyntax node, SemanticModel model)
    {
        if (!node.RefKindKeyword.IsKind(SyntaxKind.None) ||
            node.Parent is not ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } list ||
            model.GetSymbol(invocation) is not IMethodSymbol method ||
            !(method.HasAttribute(KnownAttributes.GpuDeviceFunction) || DelegateInvocation.IsDelegateInvoke(method)) ||
            method.FindParameter(list.Arguments, list.Arguments.IndexOf(node)) is not { RefKind: RefKind.None } parameter)
        {
            return false;
        }

        return GpuCodeConstraints.IsString(parameter.Type);
    }

    /// <summary>
    /// Writes <paramref name="expression"/> as the value of a string in device code, as
    /// <see cref="DeviceStringValue.GetKind"/> decides it; an expression the device cannot make is GSH0002.
    /// </summary>
    public static void AppendValue(ExpressionSyntax expression, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var writer = context.Emitter.Writer;
        switch (DeviceStringValue.GetKind(expression, model))
        {
            case DeviceStringKind.Constant:
                AppendConstant(DeviceStringValue.GetConstantText(expression, model) ?? "", ref context);
                return;
            case DeviceStringKind.Null:
                writer.Append(GSharpInternalNames.Prelude.StringView).Append("{}");
                return;
            case DeviceStringKind.Parameter:
                context.Visitor.Visit(expression);
                return;
            case DeviceStringKind.Conditional:
                AppendConditional(Unparenthesize(expression) as ConditionalExpressionSyntax, ref context);
                return;
            case DeviceStringKind.Coalesce:
                AppendCoalesce(Unparenthesize(expression) as BinaryExpressionSyntax, ref context);
                return;
            default:
                context.Reporter.Fail(GSharpDiagnostics.StringNotSupported, expression, UnsupportedValueArgument);
                context.Visitor.AppendUnsupportedPlaceholder(expression);
                return;
        }
    }

    /// <summary>Writes <c>__gsharp_string_of(u"&lt;text&gt;")</c>, the constant <paramref name="text"/> as a device string.</summary>
    public static void AppendConstant(string text, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append(GSharpInternalNames.Prelude.StringOf);
        using (writer.Parentheses())
        {
            CppStringLiteral.AppendUtf16(writer, text);
        }
    }

    // (<condition>?<when true>:<when false>)
    private static void AppendConditional(ConditionalExpressionSyntax? node, ref TranspileContext context)
    {
        if (node is null)
        {
            return;
        }

        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            context.Visitor.Visit(node.Condition);
            writer.Append('?');
            AppendValue(node.WhenTrue, ref context);
            writer.Append(':');
            AppendValue(node.WhenFalse, ref context);
        }
    }

    // x ?? y: a constant x is x or y at compile time; a parameter x is read twice, which has no effect
    // (<x>.data!=nullptr?<x>:<y>)
    private static void AppendCoalesce(BinaryExpressionSyntax? node, ref TranspileContext context)
    {
        if (node is null)
        {
            return;
        }

        var model = context.Query.SemanticModel;
        switch (DeviceStringValue.GetKind(node.Left, model))
        {
            case DeviceStringKind.Constant:
                AppendValue(node.Left, ref context);
                return;
            case DeviceStringKind.Null:
                AppendValue(node.Right, ref context);
                return;
        }

        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            AppendValue(node.Left, ref context);
            writer.Append(".data!=nullptr?");
            AppendValue(node.Left, ref context);
            writer.Append(':');
            AppendValue(node.Right, ref context);
        }
    }

    private static ExpressionSyntax Unparenthesize(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    /// <summary>
    /// Writes the <c>Length</c> of a string that is not a constant, <c>__gsharp_string_length(&lt;value&gt;, &lt;site&gt;)</c>:
    /// a null string fails as <see cref="NullReferenceException"/> does.
    /// </summary>
    /// <returns>Whether <paramref name="node"/> is the <c>Length</c> of a device string and was written.</returns>
    public static bool TryAppendLength(MemberAccessExpressionSyntax node, ISymbol? symbol, ref TranspileContext context)
    {
        if (symbol is not IPropertySymbol { Name: nameof(string.Length), ContainingType.SpecialType: SpecialType.System_String } ||
            !DeviceStringValue.IsSupported(node.Expression, context.Query.SemanticModel))
        {
            return false;
        }

        var site = ArrayNullCheckEmitter.PlanSite(node, null, NullMessage, NullTrapKind, ref context);
        var writer = context.Emitter.Writer;
        writer.Append(GSharpInternalNames.Prelude.StringLength);
        using (writer.Parentheses())
        {
            AppendValue(node.Expression, ref context);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, site);
        }

        return true;
    }

    /// <summary>
    /// Writes <c>s[i]</c> of a string that is not a constant, <c>__gsharp_string_at(&lt;value&gt;, &lt;index&gt;, &lt;site&gt;)</c>:
    /// the UTF-16 code unit, with the failures of a null string and of an index outside the string.
    /// </summary>
    /// <returns>Whether <paramref name="node"/> is the element of a device string and was written.</returns>
    public static bool TryAppendElement(ElementAccessExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (node.ArgumentList.Arguments is not [var argument] ||
            model.GetTypeSymbol(node.Expression) is not { SpecialType: SpecialType.System_String } ||
            model.GetConvertedTypeSymbol(argument.Expression) is not { SpecialType: SpecialType.System_Int32 } ||
            !DeviceStringValue.IsSupported(node.Expression, model))
        {
            return false;
        }

        var nullSite = ArrayNullCheckEmitter.PlanSite(node, null, NullMessage, NullTrapKind, ref context);
        var indexSite = ArrayNullCheckEmitter.PlanSite(node, null, IndexMessage, IndexTrapKind, ref context);
        var writer = context.Emitter.Writer;
        writer.Append(GSharpInternalNames.Prelude.StringAt);
        using (writer.Parentheses())
        {
            AppendValue(node.Expression, ref context);
            writer.Append(", ");
            context.Visitor.Visit(argument.Expression);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, nullSite);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, indexSite);
        }

        return true;
    }

    /// <summary>
    /// Writes <c>a == b</c> and <c>a != b</c> of two strings that are not both constants as
    /// <c>__gsharp_string_equals(a, b)</c> (ordinal, a null string equals only null); <c>s == null</c> is that call with
    /// the null string.
    /// </summary>
    /// <returns>Whether <paramref name="node"/> compares two strings and was written.</returns>
    public static bool TryAppendEquality(BinaryExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (!node.IsKind(SyntaxKind.EqualsExpression) && !node.IsKind(SyntaxKind.NotEqualsExpression) ||
            !GpuCodeConstraints.IsString(model.GetConvertedTypeSymbol(node.Left)) ||
            !GpuCodeConstraints.IsString(model.GetConvertedTypeSymbol(node.Right)))
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            writer.AppendIf(node.IsKind(SyntaxKind.NotEqualsExpression), "!");
            writer.Append(GSharpInternalNames.Prelude.StringEquals);
            using (writer.Parentheses())
            {
                AppendValue(node.Left, ref context);
                writer.Append(", ");
                AppendValue(node.Right, ref context);
            }
        }

        return true;
    }

    /// <summary>
    /// Writes <c>s is null</c> and <c>s is not null</c> of a string as <c>(&lt;value&gt;.data==nullptr)</c> and
    /// <c>(&lt;value&gt;.data!=nullptr)</c>.
    /// </summary>
    /// <returns>Whether <paramref name="node"/> is such a test of a string and was written.</returns>
    public static bool TryAppendNullTest(IsPatternExpressionSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        var isNull = IsNullTest(node, negated: false);
        var isNotNull = IsNullTest(node, negated: true);
        if (!(isNull || isNotNull) || !GpuCodeConstraints.IsString(model.GetTypeSymbol(node.Expression)))
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            AppendValue(node.Expression, ref context);
            writer.Append(isNull ? ".data==nullptr" : ".data!=nullptr");
        }

        return true;
    }

    /// <summary>Whether <paramref name="node"/> is <c>x is null</c> or <c>x is not null</c>.</summary>
    public static bool IsNullPattern(IsPatternExpressionSyntax node) => IsNullTest(node, negated: false) || IsNullTest(node, negated: true);

    private static bool IsNullTest(IsPatternExpressionSyntax node, bool negated) => negated
        ? node.Pattern is UnaryPatternSyntax
        {
            Pattern: ConstantPatternSyntax { Expression: LiteralExpressionSyntax notNullLiteral }
        } negation && negation.IsKind(SyntaxKind.NotPattern) && notNullLiteral.IsKind(SyntaxKind.NullLiteralExpression)
        : node.Pattern is ConstantPatternSyntax { Expression: LiteralExpressionSyntax nullLiteral } &&
          nullLiteral.IsKind(SyntaxKind.NullLiteralExpression);

    /// <summary>
    /// Writes <c>string.IsNullOrEmpty(s)</c> of a device string as <c>__gsharp_string_is_null_or_empty(&lt;value&gt;)</c>.
    /// </summary>
    public static void AppendIsNullOrEmpty(ExpressionSyntax argument, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append(GSharpInternalNames.Prelude.StringIsNullOrEmpty);
        using (writer.Parentheses())
        {
            AppendValue(argument, ref context);
        }
    }

    /// <summary>
    /// Writes <c>foreach (char c in s)</c> over a string that is not a constant as a counted loop over its code units:
    /// <c>for(int i = 0; i &lt; __gsharp_string_length(s, site); i++) { char c = __gsharp_string_at(s, i, site); ... }</c>.
    /// </summary>
    /// <returns>Whether the source of <paramref name="node"/> is a device string and the loop was written.</returns>
    public static bool TryTranspileForEach(ForEachStatementSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (model.GetTypeSymbol(node.Expression) is not { SpecialType: SpecialType.System_String } ||
            !DeviceStringValue.IsSupported(node.Expression, model))
        {
            return false;
        }

        var writer = context.Emitter.Writer;
        var index = GSharpInternalNames.Lowering.ForEachStringIndexPrefix + context.Emitter.ForEachElementCounter++;
        var nullSite = ArrayNullCheckEmitter.PlanSite(node.Expression, null, NullMessage, NullTrapKind, ref context);
        writer.Append($"for(int {index} = 0; {index} < ");
        writer.Append(GSharpInternalNames.Prelude.StringLength);
        using (writer.Parentheses())
        {
            AppendValue(node.Expression, ref context);
            writer.Append(", ");
            NullCheckSiteWriter.AppendSite(writer, nullSite);
        }

        writer.AppendLine($"; {index}++)");
        using (writer.Scope())
        {
            if (node.Type.IsVar)
            {
                writer.Append("auto ");
            }
            else
            {
                context.Emitter.Dialect.AppendType(ref context, model.GetTypeSymbol(node.Type));
                writer.Append(' ');
            }

            CppNameResolver.AppendDeclaredName(node, node.Identifier, ref context);
            writer.Append(" = ").Append(GSharpInternalNames.Prelude.StringAt);
            using (writer.Parentheses())
            {
                AppendValue(node.Expression, ref context);
                writer.Append($", {index}, ");
                NullCheckSiteWriter.AppendSite(writer, nullSite);
                writer.Append(", ");
                NullCheckSiteWriter.AppendSite(writer, nullSite);
            }

            writer.AppendLine(";");
            LoopBodyWriter.WriteInOpenScope(node, node.Statement, visitBlockDirectlyWhenUnlabeled: false, ref context);
        }

        return true;
    }
}
