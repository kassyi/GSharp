#nullable enable
using Kassyi.GSharp.Compiler.Backends;
using Kassyi.GSharp.Compiler.Extensions;
using Kassyi.GSharp.Naming;
using Kassyi.GSharp.Compiler.Backends.Cpp;
using Kassyi.GSharp.Compiler.Backends.Cpp.Support;
using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Bodies;
using Kassyi.GSharp.Compiler.Ir.Decisions;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Sequencing;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Spells every expression of a method that the C++ writer supports twice, once from the IR and once with the syntax
/// rules of the same dialect, and compares the two texts. The syntax route is the oracle: a form whose texts differ
/// is not supported until the writer is fixed.
/// </summary>
/// <remarks>
/// One key is the exception: <c>IrConstant/Null</c>. The IR holds <c>null</c>, <c>default</c>, <c>default(T)</c> and
/// <c>(T)null</c> as one constant, which the syntax route spells by the shape of the syntax, so it cannot be the
/// oracle there. That key is compared with the rule by type (the empty view for an array, the zero value for any other
/// type, with the type spelled by the syntax route), which the writer also implements: its count is a check of the
/// spelling of the type only and cannot fail on the rule. The real checks of null are the <c>NullSpelling</c> difference
/// of <c>IrCppRouteTests</c> (the text of a whole method) and the native run of <c>IrNullSpellingTests</c> (the value).
/// </remarks>
internal static class IrCppSpellingComparer
{
    private const string UnsupportedPlaceholder = "/*unsupported:";

    /// <summary>
    /// Spells every supported expression of the body of <paramref name="method"/> from the IR and with the syntax rules
    /// of <paramref name="dialect"/>, and compares them. The body is the one before any split, decided and sequenced
    /// for the route of the dialect, whether or not the whole method is eligible.
    /// </summary>
    public static IrSpellingReport Compare(Compilation compilation, IMethodSymbol method, ITranspilerDialect dialect)
    {
        var report = new IrSpellingReport();
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        if (front.Classified is not { } classified ||
            method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not { } declaration)
        {
            return report;
        }

        var profile = CppBodyProfile.For(dialect);
        var decisions = IrDecisionTestContext.Create(compilation, classified, dialect);
        var decided = IrDecisions.Decide(classified, decisions);
        var sequenced = IrSequencer.Sequence(decided, new IrSequenceContext(decisions));
        var body = new IrBody(front, profile, decided, sequenced, decisions);
        var names = IrCppNames.Create(body, new TranspilerCppNameSource());

        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        using var visitor = RoslynToCudaVisitor.Rent(dialect, model);
        var outputs = new IrEmissionOutputs(compilation, method.Name, null, [],
            ImmutableArray.CreateBuilder<INamedTypeSymbol>(), ImmutableArray.CreateBuilder<IMethodSymbol>());
        var context = new IrCppContext(new TranspilationCppEnvironment(visitor, profile), names, outputs, body,
            IrCppReturnForm.DeviceFunction);

        var where = method.ContainingType.Name + "." + method.Name;
        Walk(sequenced.Body, null, null, new Spelling(declaration.SyntaxTree.GetRoot(), visitor, context, profile, where,
            report));
        return report;
    }

    // Everything one comparison of a method needs, so that the walk passes one thing
    private sealed record Spelling(SyntaxNode Root, RoslynToCudaVisitor Visitor, IrCppContext Context,
        CppBodyProfile Profile, string Method, IrSpellingReport Report);

    private static void Walk(IrNode node, IrNode? parent, IrNode? grandparent, Spelling spelling)
    {
        if (node is IrExpression { Source.Synthesized: false } expression &&
            IrCppSupport.Of(expression, parent, spelling.Profile) is { IsSupported: true } support)
        {
            CompareExpression(expression, parent, grandparent,
                IrSupportKey.Of(spelling.Profile.Route, expression, support), spelling);
        }

        foreach (var child in IrNodeChildren.Of(node))
        {
            Walk(child, node, parent, spelling);
        }
    }

    private static void CompareExpression(IrExpression expression, IrNode? parent, IrNode? grandparent,
        IrSupportKey key, Spelling spelling)
    {
        // The syntax route spells a conversion around the operand it converts in the one text that writes the operand.
        // While the writer has no row for the conversion, no body that holds it takes the IR route, and the text of
        // the operand alone is not one the syntax route ever writes
        if (parent is IrExpression { Source.Span: var parentSpan } &&
            parentSpan == expression.Source.Span && !IrCppSupport.Of(parent, grandparent, spelling.Profile).IsSupported)
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // The value of a sequence is the form the sequence was made of, at the span of the whole form: the syntax
        // route writes that span as the lambda around it, which the comparison of the sequence itself covers
        if (parent is IrSequence { Value: var value } && value == expression)
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // A binary operator whose sequence was flattened into the sequence of the operator around it is the initializer
        // of a temporary there, over temporaries of its own. The syntax route writes it only as the combination inside
        // the lambda of the outer operator, never as a text of its own
        if (IsFlattenedOperand(expression, parent, grandparent))
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // The syntax route spells an operand it has no row for as the whole text; the IR writer stops at it, so the
        // text of the expression is not one that the IR writer can give until every operand below it has a row. A
        // form written as its value does not write its operands (the comparison of two constant strings is the bool
        // C# folds it to), so it is compared whatever its operands are
        if (!IrCppSupport.Of(expression, parent, spelling.Profile).WritesNoOperands &&
            HasUnspellableOperand(expression, spelling.Profile))
        {
            spelling.Report.AddUnobservable(key);
            return;
        }

        // The IR holds null, default and default(T) as one constant, which the syntax route spells by the shape of the
        // syntax. The IR writer spells it by its type, so the rule by type is the oracle, with the type spelled by the
        // syntax route
        if (expression is IrConstant { Value: null } nullConstant)
        {
            spelling.Report.AddComparison(key, SpellNullByType(nullConstant, spelling),
                SpellFromIrOrMessage(expression, spelling), spelling.Method + " [null by type]");
            return;
        }

        var syntax = SyntaxOf(expression, spelling.Root);
        if (syntax is null)
        {
            spelling.Report.AddComparison(key, "<no syntax at the span>", "", spelling.Method);
            return;
        }

        string legacy;
        try
        {
            legacy = SpellWithSyntax(syntax, spelling.Visitor);
        }
        catch (InvalidOperationException)
        {
            spelling.Report.AddLegacyFailure(key);
            return;
        }

        // The syntax route writes a placeholder where it reports that it does not support the syntax: it has no text
        // of the expression to compare with
        if (legacy.Contains(UnsupportedPlaceholder, StringComparison.Ordinal))
        {
            spelling.Report.AddLegacyFailure(key);
            return;
        }

        spelling.Report.AddComparison(key, legacy, SpellFromIrOrMessage(expression, spelling),
            spelling.Method + " [" + Describe(expression, syntax) + "]");
    }

    // A binary operator that reads a temporary and is the initializer of a temporary (below its implicit conversions)
    private static bool IsFlattenedOperand(IrExpression expression, IrNode? parent, IrNode? grandparent) =>
        expression is IrBinary binary &&
        (parent is IrLocalDeclaration { Variable.Kind: IrVariableKind.Temporary } ||
         (parent is IrConversion && grandparent is IrLocalDeclaration { Variable.Kind: IrVariableKind.Temporary })) &&
        (ReadsTemporary(binary.Left) || ReadsTemporary(binary.Right));

    private static bool ReadsTemporary(IrExpression operand)
    {
        while (operand is IrConversion conversion)
        {
            operand = conversion.Operand;
        }

        return operand is IrVariableReference { Variable.Kind: IrVariableKind.Temporary };
    }

    // Whether a node below the expression is one the writer has no row for on the route of the profile. A child
    // written as its value does not write its own operands, so the walk does not go below it
    private static bool HasUnspellableOperand(IrNode node, CppBodyProfile profile)
    {
        foreach (var child in IrNodeChildren.Of(node))
        {
            var support = IrCppSupport.Of(child, node, profile);
            if (!support.IsSupported || (!support.WritesNoOperands && HasUnspellableOperand(child, profile)))
            {
                return true;
            }
        }

        return false;
    }

    private static string SpellFromIrOrMessage(IrExpression expression, Spelling spelling)
    {
        try
        {
            return SpellFromIr(expression, spelling);
        }
        catch (InvalidOperationException exception)
        {
            return "<" + exception.Message + ">";
        }
    }

    // <type>() for an array or a span, __gsharp_type<type>() for any other type, in as many parentheses as the node has
    private static string SpellNullByType(IrConstant constant, Spelling spelling)
    {
        using var writer = new SourceWriter();
        spelling.Visitor.Context.Emitter.Writer = writer;
        var isView = constant.Type.IsArrayLikeType();
        for (var i = 0; i < constant.Parentheses; i++)
        {
            writer.Append('(');
        }

        if (!isView)
        {
            writer.Append(GSharpInternalNames.Prelude.TypedValue).Append('<');
        }

        spelling.Profile.Dialect.AppendType(ref spelling.Visitor.Context, constant.Type);
        writer.Append(isView ? "()" : ">()");

        for (var i = 0; i < constant.Parentheses; i++)
        {
            writer.Append(')');
        }

        return writer.ToString();
    }

    // What the IR node and the syntax at its span are, for a difference to be told apart
    private static string Describe(IrExpression expression, ExpressionSyntax syntax) =>
        expression is IrConstant constant
            ? $"{syntax.Kind()} type={constant.Type.Name} literal={constant.LiteralText ?? "-"} " +
              $"origin={(constant.Origin is null ? "-" : "yes")} use={constant.Decided.TypeAtUse.Name}"
            : syntax.Kind().ToString();

    // The syntax of the expression and as many parentheses around it as the IR node keeps: the IR drops the
    // parentheses of a node that a pass moves, and the node is then the expression without them
    private static ExpressionSyntax? SyntaxOf(IrExpression expression, SyntaxNode root)
    {
        var syntax = IrClassificationEquivalence.FindExpression(root, expression.Source.Span);
        for (var i = 0; i < expression.Parentheses && syntax is not null; i++)
        {
            syntax = syntax.Parent as ParenthesizedExpressionSyntax;
        }

        return syntax;
    }

    private static string SpellWithSyntax(ExpressionSyntax syntax, RoslynToCudaVisitor visitor)
    {
        using var writer = new SourceWriter();
        visitor.Context.Emitter.Writer = writer;
        visitor.Visit(syntax);
        return writer.ToString();
    }

    private static string SpellFromIr(IrExpression expression, Spelling spelling)
    {
        using var writer = new SourceWriter();
        spelling.Visitor.Context.Emitter.Writer = writer;
        IrCppExpressionWriter.Write(expression, spelling.Context);
        return writer.ToString();
    }
}
