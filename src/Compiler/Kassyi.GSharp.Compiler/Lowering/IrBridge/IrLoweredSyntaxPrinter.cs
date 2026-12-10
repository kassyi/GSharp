using Kassyi.GSharp.Compiler.Ir;
using Kassyi.GSharp.Compiler.Ir.Expressions;
using Kassyi.GSharp.Compiler.Ir.Splitting;
using Kassyi.GSharp.Compiler.Ir.Statements;

namespace Kassyi.GSharp.Compiler.Lowering;

/// <summary>
/// Writes a statement whose split plan was applied on the IR (<see cref="IrLoweredStatement"/>) back as the syntax the
/// lowering passes after it read: a copy of the prepared statement in which the nodes replaced by temporaries are
/// replaced, and the few statements the syntax-based passes build for the same purpose.
/// </summary>
/// <remarks>
/// The passes after it find the type and symbol of every node through its original span, so no node is built from the
/// IR: an expression is always the copy of its syntax (<see cref="IrSyntaxIndex"/>). What is built:
/// <list type="bullet">
/// <item><description><c>var t = &lt;copy&gt;;</c>, as <see cref="WarpInstructionRewriter"/> declares a temporary (the
/// temporary of an operand carries <see cref="LoweringAnnotations.ArgumentTempAnnotationKind"/>);</description></item>
/// <item><description><c>ref var t = ref &lt;copy&gt;;</c> (<c>ref readonly var</c>), the reference a stack keeps to a
/// location, declared with its initializer where the location is selected;</description></item>
/// <item><description><c>var t = default;</c> / <c>var t = &lt;left&gt;;</c>, <c>if (...) { ...; t = ...; }</c>, as
/// <see cref="ConditionalEvaluationRewriter"/> writes a conditional;</description></item>
/// <item><description><c>&lt;type&gt; x;</c> before the first statement written for the statement, for each
/// <c>out &lt;type&gt; x</c> a call that splits declares: an operand before the call may assign or read
/// <c>x</c>, as C# scopes it to the statement;</description></item>
/// <item><description><c>t op= &lt;value&gt;; &lt;target&gt; = t;</c>, the completion of a compound assignment (the
/// first is a copy of the compound assignment with its target replaced, so it keeps its original
/// span);</description></item>
/// <item><description><c>{ var t = &lt;location&gt;; }</c>, the check of a location: the block ends the scope of the
/// temporary before any split, so it never becomes a frame field.</description></item>
/// </list>
/// A reference to a temporary carries no original span: the identity of a temporary is its name
/// (<see cref="LoweringIdentity"/>), and a name without a symbol is what <see cref="SpilledArguments"/> leaves in
/// place.
/// A node with no syntax to copy makes the statement unprintable, never a stand-in.
/// </remarks>
/// <param name="index">The syntax of the prepared statement.</param>
/// <param name="names">The names of the temporaries of the method.</param>
/// <param name="compilation">The compilation of the method.</param>
internal sealed class IrLoweredSyntaxPrinter(IrSyntaxIndex index, LoweringTempNames names, Compilation compilation)
{
    private readonly Dictionary<IrVariable, Temporary> _temporaries = [];
    private readonly Dictionary<IrVariable, IrSpillTemporary> _made = [];

    /// <summary>
    /// Adds the statements of <paramref name="lowered"/> to <paramref name="output"/>; <see langword="false"/> when a
    /// node has no syntax to copy, and then <paramref name="output"/> is incomplete and the names given are lost.
    /// </summary>
    /// <param name="lowered">The statement with its plan applied.</param>
    /// <param name="prepared">The statement of the prepared body it was planned for.</param>
    /// <param name="output">The statements written.</param>
    /// <param name="remaining">The copy of what is left of the statement, when something is left.</param>
    public bool TryPrint(IrLoweredStatement lowered, StatementSyntax prepared,
        ImmutableArray<StatementSyntax>.Builder output, out StatementSyntax? remaining)
    {
        remaining = null;
        foreach (var temporary in lowered.Temporaries)
        {
            _made[temporary.Variable] = temporary;
        }

        var head = new OutDeclarationHead(output, output.Count, prepared);
        foreach (var statement in lowered.Statements)
        {
            if (ReferenceEquals(statement, lowered.Remaining))
            {
                if (!TryPrintRemaining(statement, prepared, output, ref head, out remaining))
                {
                    return false;
                }
            }
            else if (!TryPrintStep(statement, output, ref head))
            {
                return false;
            }
        }

        return !head.Clashes;
    }

    /// <summary>
    /// The copy of <paramref name="statement"/>, a statement without a plan of a declaration of several locals:
    /// <c>&lt;type&gt; &lt;declarator&gt;;</c>.
    /// </summary>
    public bool TryPrintDeclarator(IrLocalDeclaration statement, LocalDeclarationStatementSyntax prepared,
        [NotNullWhen(true)] out StatementSyntax? printed) =>
        TryPrintDeclaration(statement, prepared, out printed);

    // A statement written before what is left: a temporary, a conditional, a check or the store of a compound
    private bool TryPrintStep(IrStatement statement, ImmutableArray<StatementSyntax>.Builder output,
        ref OutDeclarationHead head) => statement switch
    {
        IrLocalDeclaration { Variable.Kind: IrVariableKind.Temporary } declaration =>
            TryDeclare(declaration, output, ref head),
        IrIf @if => TryPrintConditional(@if, output, ref head),
        IrExpressionStatement { Expression: IrAssignment { Target: IrDiscard } check } =>
            TryPrintCheck(check, output),
        IrExpressionStatement { Expression: IrAssignment { Target: IrVariableReference target } assignment }
            when target.Variable.Kind == IrVariableKind.Temporary => TryAssignTemporary(assignment, output),
        IrExpressionStatement { Expression: IrCompoundAssignment compound } => TryApplyCompound(compound, output),
        IrExpressionStatement { Expression: IrAssignment { Value: IrVariableReference value } store }
            when value.Variable.Kind == IrVariableKind.Temporary => TryStoreCompound(store, value, output),
        _ => false
    };

    private bool TryPrintRemaining(IrStatement statement, StatementSyntax prepared,
        ImmutableArray<StatementSyntax>.Builder output, ref OutDeclarationHead head, out StatementSyntax? remaining)
    {
        remaining = null;
        if (prepared is LocalDeclarationStatementSyntax { Declaration.Variables.Count: > 1 } declaration)
        {
            if (statement is not IrLocalDeclaration local || !TryPrintDeclaration(local, declaration, out remaining))
            {
                return false;
            }

            output.Add(remaining);
            return true;
        }

        // An if keeps its branches: only its condition was planned
        IrNode replaced = statement is IrIf @if ? @if.Condition : statement;
        if (!TryReplaceTemporaries(prepared, replaced, out var copy) || copy is not StatementSyntax printed)
        {
            return false;
        }

        if (statement is IrExpressionStatement { Expression: IrCall { Classification.Split.IsSplit: true } } &&
            printed is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } callStatement)
        {
            printed = callStatement.WithExpression(DeclareOutArguments(call, ref head));
        }

        remaining = printed;
        output.Add(printed);
        return true;
    }

    // <type> <declarator'>; one local of a declaration of several
    private bool TryPrintDeclaration(IrLocalDeclaration statement, LocalDeclarationStatementSyntax prepared,
        [NotNullWhen(true)] out StatementSyntax? printed)
    {
        printed = null;
        if (!index.TryGet(statement.Source, out var syntax) || syntax is not VariableDeclaratorSyntax declarator ||
            declarator.Parent != prepared.Declaration ||
            !TryReplaceTemporaries(declarator, statement, out var copy) ||
            copy is not VariableDeclaratorSyntax replaced)
        {
            return false;
        }

        printed = prepared.WithDeclaration(
            prepared.Declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(replaced.WithoutTrivia()))
        );
        return true;
    }

    // var t = <value'>; and, for the temporary of a conditional, var t = default; or var t = <left'>;
    private bool TryDeclare(IrLocalDeclaration declaration, ImmutableArray<StatementSyntax>.Builder output,
        ref OutDeclarationHead head)
    {
        if (!_made.TryGetValue(declaration.Variable, out var made) ||
            !index.TryGet(made.Origin.Source, out var origin) || declaration.Initializer is not { } initializer)
        {
            return false;
        }

        if (made.Kind == IrTemporaryKind.Condition)
        {
            return TryDeclareCondition(declaration.Variable, initializer, origin, output);
        }

        if (!TryPrintExpression(initializer, out var value))
        {
            return false;
        }

        if (made.Kind == IrTemporaryKind.Reference)
        {
            output.Add(DeclareReference(Name(declaration.Variable, made.Kind, origin), value.WithoutTrivia(),
                declaration.Variable.RefKind == RefKind.RefReadOnly, origin));
            return true;
        }

        if (made.Kind != IrTemporaryKind.Argument && value is InvocationExpressionSyntax call)
        {
            value = DeclareOutArguments(call, ref head);
        }

        value = WithParentheses(origin, value);

        var name = Name(declaration.Variable, made.Kind, origin);
        output.Add(made.Kind == IrTemporaryKind.Argument
            ? LoweringSyntax.DeclareTemporary(name, value.WithoutTrivia().WithSpilledTypeSpanFrom(origin, compilation),
                origin, compilation, new SyntaxAnnotation(LoweringAnnotations.ArgumentTempAnnotationKind))
            : LoweringSyntax.DeclareTemporary(name, value.WithSpilledTypeSpanFrom(origin, compilation), origin,
                compilation));
        return true;
    }

    // ref var t = ref <value>;     (ref readonly var for a read-only reference). The declarator carries the spilled type
    // span of the location, as the declarator of a value does
    private LocalDeclarationStatementSyntax DeclareReference(string name, ExpressionSyntax value, bool isReadOnly,
        SyntaxNode origin)
    {
        var declarator = SyntaxFactory.VariableDeclarator(SyntaxFactory.Identifier(name))
            .WithInitializer(SyntaxFactory.EqualsValueClause(SyntaxFactory.RefExpression(value)))
            .WithSpilledTypeSpanFrom(origin, compilation)
            .WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.RefTempAnnotationKind));
        var type = SyntaxFactory.RefType(
            SyntaxFactory.Token(SyntaxKind.RefKeyword),
            isReadOnly ? SyntaxFactory.Token(SyntaxKind.ReadOnlyKeyword) : default,
            SyntaxFactory.IdentifierName("var")
        );
        return SyntaxFactory.LocalDeclarationStatement(
            SyntaxFactory.VariableDeclaration(type, SyntaxFactory.SingletonSeparatedList(declarator))
        ).NormalizeWhitespace();
    }

    // var t = default; (?:, the default carries the span of the conditional, which gives it its type) or
    // var t = <left'>; (&&, ||)
    private bool TryDeclareCondition(IrVariable variable, IrExpression initializer, SyntaxNode origin,
        ImmutableArray<StatementSyntax>.Builder output)
    {
        ExpressionSyntax value;
        if (initializer is IrDefaultValue)
        {
            if (origin is not ConditionalExpressionSyntax)
            {
                return false;
            }

            value = SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression).WithOriginalSpanFrom(origin);
        }
        else if (TryPrintExpression(initializer, out var left))
        {
            value = left.WithoutTrivia();
        }
        else
        {
            return false;
        }

        output.Add(LoweringSyntax.DeclareLocal(Name(variable, IrTemporaryKind.Condition, origin), value));
        return true;
    }

    // if (<cond'>) { ...; t = <when true'>; } else { ...; t = <when false'>; }
    // if (t) { ...; t = <right'>; }     (if (!t) for ||)
    private bool TryPrintConditional(IrIf @if, ImmutableArray<StatementSyntax>.Builder output,
        ref OutDeclarationHead head)
    {
        ExpressionSyntax condition;
        if (@if.Else is null)
        {
            if (!TryGuard(@if.Condition, out var guard))
            {
                return false;
            }

            condition = guard;
        }
        else if (TryPrintExpression(@if.Condition, out var printed))
        {
            condition = printed.WithoutTrivia();
        }
        else
        {
            return false;
        }

        if (!TryPrintBranch(@if.Then, ref head, out var then))
        {
            return false;
        }

        if (@if.Else is null)
        {
            output.Add(SyntaxFactory.IfStatement(condition, then));
            return true;
        }

        if (!TryPrintBranch(@if.Else, ref head, out var @else))
        {
            return false;
        }

        output.Add(SyntaxFactory.IfStatement(condition, then, SyntaxFactory.ElseClause(@else)));
        return true;
    }

    // t or !t, the temporary of && or || holding the left operand
    private bool TryGuard(IrExpression condition, [NotNullWhen(true)] out ExpressionSyntax? guard)
    {
        guard = condition switch
        {
            IrVariableReference reference when _temporaries.TryGetValue(reference.Variable, out var temporary) =>
                SyntaxFactory.IdentifierName(temporary.Name),
            IrUnary { Operand: IrVariableReference reference } when
                _temporaries.TryGetValue(reference.Variable, out var temporary) =>
                SyntaxFactory.PrefixUnaryExpression(SyntaxKind.LogicalNotExpression,
                    SyntaxFactory.IdentifierName(temporary.Name)),
            _ => null
        };
        return guard is not null;
    }

    private bool TryPrintBranch(IrStatement branch, ref OutDeclarationHead head,
        [NotNullWhen(true)] out BlockSyntax? block)
    {
        block = null;
        if (branch is not IrBlock irBlock)
        {
            return false;
        }

        var statements = ImmutableArray.CreateBuilder<StatementSyntax>(irBlock.Statements.Length);
        foreach (var statement in irBlock.Statements)
        {
            if (!TryPrintStep(statement, statements, ref head))
            {
                return false;
            }
        }

        block = SyntaxFactory.Block(statements);
        return true;
    }

    // t = <value'>; the value of a branch of a conditional
    private bool TryAssignTemporary(IrAssignment assignment, ImmutableArray<StatementSyntax>.Builder output)
    {
        if (assignment.Target is not IrVariableReference target ||
            !_temporaries.TryGetValue(target.Variable, out var temporary) ||
            !TryPrintExpression(assignment.Value, out var value))
        {
            return false;
        }

        // [WHY] The store back into a reference temporary names it as a read does: the C++ writer finds the marker on the
        // name to write the pointed-to value
        ExpressionSyntax name = temporary.Kind == IrTemporaryKind.Reference
            ? Reference(temporary)
            : SyntaxFactory.IdentifierName(temporary.Name);
        output.Add(Assign(name, value));
        return true;
    }

    // { var t = <location'>; }: the location is evaluated for its checks only
    private bool TryPrintCheck(IrAssignment check, ImmutableArray<StatementSyntax>.Builder output)
    {
        if (!index.TryGet(check.Value.Source, out var origin) || !TryPrintExpression(check.Value, out var location))
        {
            return false;
        }

        var declaration = LoweringSyntax.DeclareTemporary(
            names.NextArgument(),
            location.WithoutTrivia().WithSpilledTypeSpanFrom(origin, compilation),
            origin,
            compilation,
            new SyntaxAnnotation(LoweringAnnotations.ArgumentTempAnnotationKind)
        );
        output.Add(SyntaxFactory.Block(declaration));
        return true;
    }

    // t op= <value'>; a copy of the compound assignment with its target replaced by the temporary
    private bool TryApplyCompound(IrCompoundAssignment compound, ImmutableArray<StatementSyntax>.Builder output)
    {
        if (compound.Target is not IrVariableReference target ||
            !_temporaries.TryGetValue(target.Variable, out var temporary) ||
            !index.TryGet(compound.Source, out var syntax) || syntax is not AssignmentExpressionSyntax assignment ||
            !TryCollect(assignment, compound.Value, out var replacements) ||
            replacements.ContainsKey(assignment.Left))
        {
            return false;
        }

        replacements[assignment.Left] = Reference(temporary);
        if (Replace(assignment, replacements) is not ExpressionSyntax applied)
        {
            return false;
        }

        output.Add(SyntaxFactory.ExpressionStatement(applied.WithoutTrivia()));
        return true;
    }

    // <target'> = t;
    private bool TryStoreCompound(IrAssignment store, IrVariableReference value,
        ImmutableArray<StatementSyntax>.Builder output)
    {
        if (!_temporaries.TryGetValue(value.Variable, out var temporary) ||
            !TryPrintExpression(store.Target, out var target))
        {
            return false;
        }

        output.Add(SyntaxFactory.ExpressionStatement(
            SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression,
                target.WithoutTrivia(),
                Reference(temporary)
            )
        ));
        return true;
    }

    // <name> = <value>;
    private static ExpressionStatementSyntax Assign(ExpressionSyntax name, ExpressionSyntax value) =>
        SyntaxFactory.ExpressionStatement(
            SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, name, value.WithoutTrivia())
        );

    // [WHY] A call that splits declares its out locals before it: the callee writes them on its last resume. C# scopes an
    // out variable to the statement, so an operand evaluated before the call may assign or read it (out int x, x = 7):
    // the declaration goes before the first statement written for the statement, also from a branch of a conditional
    private static InvocationExpressionSyntax DeclareOutArguments(InvocationExpressionSyntax call,
        ref OutDeclarationHead head)
    {
        var arguments = call.ArgumentList.Arguments;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.Expression is DeclarationExpressionSyntax
                {
                    Designation: SingleVariableDesignationSyntax designation
                } declaration)
            {
                var (statement, reference) = LoweringSyntax.DeclareOutVariable(declaration, designation);
                head.Add(statement, designation.Identifier.ValueText);
                arguments = arguments.Replace(argument, argument.WithExpression(reference));
            }
        }

        return call.WithArgumentList(call.ArgumentList.WithArguments(arguments));
    }

    // The copy of the syntax of an expression, with the nodes the plan replaced read from their temporaries
    private bool TryPrintExpression(IrExpression expression, [NotNullWhen(true)] out ExpressionSyntax? printed)
    {
        printed = null;
        if (expression is IrVariableReference reference && _temporaries.TryGetValue(reference.Variable, out var temp))
        {
            printed = Reference(temp);
            return true;
        }

        if (!index.TryGet(expression.Source, out var syntax) || syntax is not ExpressionSyntax ||
            !TryReplaceTemporaries(syntax, expression, out var copy))
        {
            return false;
        }

        printed = copy as ExpressionSyntax;
        return printed is not null;
    }

    private bool TryReplaceTemporaries(SyntaxNode syntax, IrNode node, [NotNullWhen(true)] out SyntaxNode? copy)
    {
        copy = null;
        if (!TryCollect(syntax, node, out var replacements))
        {
            return false;
        }

        copy = Replace(syntax, replacements);
        return true;
    }

    private static SyntaxNode Replace(SyntaxNode syntax, Dictionary<SyntaxNode, ExpressionSyntax> replacements) =>
        replacements.TryGetValue(syntax, out var whole)
            ? whole.WithTriviaFrom(syntax)
            : syntax.ReplaceNodes(replacements.Keys,
                (original, _) => replacements[original].WithTriviaFrom(original));

    // The syntax of every node below node that reads a temporary, each with the reference that replaces it; it lies in
    // syntax, found by the span of the node it replaced
    private bool TryCollect(SyntaxNode syntax, IrNode node,
        [NotNullWhen(true)] out Dictionary<SyntaxNode, ExpressionSyntax>? replacements)
    {
        replacements = [];
        foreach (var descendant in IrNodeChildren.DescendantsAndSelf(node))
        {
            if (descendant is not IrVariableReference { Variable.Kind: IrVariableKind.Temporary } reference)
            {
                continue;
            }

            if (!_temporaries.TryGetValue(reference.Variable, out var temporary) ||
                !index.TryGet(reference.Source, out var replaced) ||
                !replaced.AncestorsAndSelf().AsStackEnumerable().Any(syntax, static (n, s) => n == s) ||
                (replacements.TryGetValue(replaced, out var other) &&
                 other is IdentifierNameSyntax { Identifier.ValueText: var name } && name != temporary.Name))
            {
                replacements = null;
                return false;
            }

            replacements[OutermostParentheses(replaced, syntax)] = Reference(temporary);
        }

        return true;
    }

    // [WHY] An operation has the syntax inside the parentheses written around it; the syntax passes spill and replace
    // the parenthesized expression, so the temporary takes the parentheses with it as they do
    private static SyntaxNode OutermostParentheses(SyntaxNode node, SyntaxNode within)
    {
        while (node != within && node.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            node = parenthesized;
        }

        return node;
    }

    // value in the parentheses written around origin, each a copy that keeps its original span
    private static ExpressionSyntax WithParentheses(SyntaxNode origin, ExpressionSyntax value)
    {
        for (var parent = origin.Parent; parent is ParenthesizedExpressionSyntax parenthesized; parent = parent.Parent)
        {
            value = parenthesized.WithExpression(value);
        }

        return value;
    }

    // A temporary of an operand, a warp operation or a call carries the spilled type span of what it holds; the one of
    // a conditional carries nothing, as ConditionalEvaluationRewriter writes it
    private ExpressionSyntax Reference(Temporary temporary)
    {
        var name = SyntaxFactory.IdentifierName(temporary.Name);
        return temporary.Kind switch
        {
            IrTemporaryKind.Condition => name,
            IrTemporaryKind.Reference => name
                .WithSpilledTypeSpanFrom(temporary.Origin, compilation)
                .WithAdditionalAnnotations(new SyntaxAnnotation(LoweringAnnotations.RefTempAnnotationKind)),
            _ => name.WithSpilledTypeSpanFrom(temporary.Origin, compilation)
        };
    }

    private string Name(IrVariable variable, IrTemporaryKind kind, SyntaxNode origin)
    {
        var name = names.Next(kind);
        _temporaries[variable] = new Temporary(name, kind, origin);
        return name;
    }

    // The name of a temporary, what it holds and the syntax of the node whose value it holds
    private readonly record struct Temporary(string Name, IrTemporaryKind Kind, SyntaxNode Origin);

    // Where the declarations of the out variables of a statement go: the list of the statements written so far, at the
    // position the statement starts; each declaration is inserted there, in the order of the calls.
    // [WHY] The declaration takes the scope C# gives the out variable of a statement: the block that holds the statement,
    // or for the branch of an if without braces the block the printer gives it. When a nested scope of that block
    // declares the name again (an input that C# rejects with CS0136), the declaration would widen the scope over it, and
    // the statement is left to the syntax passes, which keep the declaration where the source has it. A lambda or local
    // function of the block may declare the name again, and C# lets it shadow the out variable, so the names inside
    // them are not read. Only the blocks and the branches of an if are rewritten (IrSplitLoweringPass.Descend); a
    // statement with any other parent (a label, a switch section) is declined, so that its scope is never changed.
    // Known limit: only the block that holds the statement is read, not the blocks around it
    private struct OutDeclarationHead(
        ImmutableArray<StatementSyntax>.Builder output, int index, StatementSyntax statement)
    {
        private HashSet<string>? _namesOfTheScope;
        private bool _scopeRead;

        public bool Clashes { get; private set; }

        public void Add(StatementSyntax declaration, string name)
        {
            if (!_scopeRead)
            {
                _namesOfTheScope = NamesDeclaredBesides(statement);
                _scopeRead = true;
            }

            // No names means a statement whose scope this does not know: it is left to the syntax passes
            if (_namesOfTheScope is null || _namesOfTheScope.Contains(name))
            {
                Clashes = true;
                return;
            }

            output.Insert(index++, declaration);
        }

        // The locals and local functions that the block of the statement declares outside the statement and outside the
        // lambdas and local functions in it
        private static HashSet<string>? NamesDeclaredBesides(StatementSyntax statement)
        {
            var names = new HashSet<string>();
            if (statement.Parent is IfStatementSyntax or ElseClauseSyntax)
            {
                // A branch without braces gets a block of its own, so no name of the code around it is in that scope
                return names;
            }

            // Under a label or in a switch section the statement shares the scope of the statements around it, and a
            // block the printer would write for it changes that scope: decline, also in a Release build
            if (statement.Parent is not BlockSyntax block)
            {
                return null;
            }

            foreach (var node in block.DescendantNodes(
                         static node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
            {
                if (statement.FullSpan.Contains(node.FullSpan))
                {
                    continue;
                }

                switch (node)
                {
                    case VariableDeclaratorSyntax declarator:
                        names.Add(declarator.Identifier.ValueText);
                        break;
                    case SingleVariableDesignationSyntax designation:
                        names.Add(designation.Identifier.ValueText);
                        break;
                    case LocalFunctionStatementSyntax function:
                        names.Add(function.Identifier.ValueText);
                        break;
                    case ForEachStatementSyntax forEach:
                        names.Add(forEach.Identifier.ValueText);
                        break;
                    case CatchDeclarationSyntax { Identifier.RawKind: not 0 } catchDeclaration:
                        names.Add(catchDeclaration.Identifier.ValueText);
                        break;
                }
            }

            return names;
        }
    }
}
