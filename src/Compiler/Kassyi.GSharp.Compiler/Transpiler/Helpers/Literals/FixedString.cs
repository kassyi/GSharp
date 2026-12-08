using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.GSharp.Compiler.Transpiler.Helpers.Literals;

/// <summary>A use of the pointer of a <c>fixed</c> statement over a string that the device cannot do.</summary>
/// <param name="Node">The syntax to report.</param>
/// <param name="Message">The GSH0003 text: a store, or a use that may store.</param>
internal readonly record struct FixedStringMisuse(SyntaxNode Node, string Message);

/// <summary>
/// What the initializer of a <c>fixed (char* p = text)</c> declarator writes: the string the device holds, and the first
/// use of the pointer that the device cannot do.
/// </summary>
/// <param name="Source">The string expression that is pinned.</param>
/// <param name="Misuse">The first store through the pointer or use that lets one escape, or <see langword="null"/>.</param>
internal readonly record struct FixedStringPlan(ExpressionSyntax Source, FixedStringMisuse? Misuse);

/// <summary>
/// <c>fixed (char* p = "abc")</c>: the pointer to the UTF-16 code units of a string, which C# ends with a zero. The
/// device holds a string as a view of constant <c>char16_t</c> units, whose literal ends with a zero as well, and a
/// null string is a view without data, so <c>p</c> is the data pointer of the view (<see cref="DeviceStringEmitter"/>).
/// </summary>
/// <remarks>
/// [WHY] The declarator was written as <c>char16_t* p = "abc"</c>, a narrow literal. A store through <c>p</c> changes
/// the interned string in C# and the read-only constant in C++ (undefined), and the C++ pointer is not <c>const</c> (a
/// local derived from it, such as <c>char* q = p;</c>, has to compile). So the pointer may only be read: every use of
/// it, and of the locals that are given a value derived from it (<c>char* q = p + 1;</c>, <c>q = p;</c>,
/// <c>&amp;p[1]</c>, a pointer cast), has to be an element read (<c>p[i]</c>, <c>*p</c>, <c>*(p + n)</c>), a comparison, or
/// the move of a derived local. Any other use (a store, a <c>ref</c> to an element, a call argument, a return, a
/// store into a field or an array) is GSH0003, since the callee or the later code may store.
/// </remarks>
internal static class FixedString
{
    /// <summary>
    /// Decides what <paramref name="declarator"/> of a <c>fixed</c> statement writes when its initializer is a string;
    /// <see langword="null"/> for any other declarator.
    /// </summary>
    public static FixedStringPlan? Plan(VariableDeclaratorSyntax declarator, SemanticModel model)
    {
        if (declarator.Parent?.Parent is not FixedStatementSyntax fixedStatement ||
            declarator.Initializer?.Value is not { } source ||
            !GpuCodeConstraints.IsString(model.GetTypeSymbol(source)))
        {
            return null;
        }

        var local = model.GetDeclaredSymbol<ILocalSymbol>(declarator);
        var scope = fixedStatement.FirstAncestorOrSelf<MemberDeclarationSyntax>() ?? (SyntaxNode)fixedStatement;
        return new FixedStringPlan(source, local is null ? null : FindMisuse(scope, local, model, []));
    }

    /// <summary>
    /// Writes <c> = const_cast&lt;char16_t*&gt;(&lt;string&gt;.data)</c> for <paramref name="plan"/>, and reports the
    /// use that the plan found.
    /// </summary>
    public static void WriteInitializer(in FixedStringPlan plan, ref TranspileContext context)
    {
        if (plan.Misuse is { } misuse)
        {
            context.Reporter.Fail(GSharpDiagnostics.UnsupportedSyntax, misuse.Node, misuse.Message);
        }

        var writer = context.Emitter.Writer;
        writer.Append(" = const_cast<char16_t*>");
        using (writer.Parentheses())
        {
            // The view is a value: the pointer is read from a parenthesized copy of it
            using (writer.Parentheses())
            {
                DeviceStringEmitter.AppendValue(plan.Source, ref context);
            }

            writer.Append(".data");
        }
    }

    // The first use, in source order, of the pointer (a local, or a parameter of a callee) or of a local derived from it
    // that is not a read; visiting holds the parameters whose callee is being checked, which recursion assumes read-only
    private static FixedStringMisuse? FindMisuse(SyntaxNode scope, ISymbol seed, SemanticModel model,
        HashSet<IParameterSymbol> visiting)
    {
        var tracked = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { seed };
        CollectDerivedLocals(scope, tracked, model);
        foreach (var node in scope.DescendantNodes())
        {
            if (node is IdentifierNameSyntax name && model.GetSymbol(name) is { } symbol && tracked.Contains(symbol) &&
                CheckUse(name, tracked, model, visiting) is { } misuse)
            {
                return misuse;
            }
        }

        return null;
    }

    // The locals that are given a pointer derived from the tracked ones, until no local is added
    private static void CollectDerivedLocals(SyntaxNode scope, HashSet<ISymbol> tracked, SemanticModel model)
    {
        var added = true;
        while (added)
        {
            added = false;
            foreach (var node in scope.DescendantNodes())
            {
                var local = node switch
                {
                    VariableDeclaratorSyntax { Initializer.Value: { } value } declarator when
                        IsDerived(value, tracked, model) => model.GetDeclaredSymbol<ILocalSymbol>(declarator),
                    AssignmentExpressionSyntax { Left: IdentifierNameSyntax left } assignment when
                        assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                        IsDerived(assignment.Right, tracked, model) => model.GetSymbol(left) as ILocalSymbol,
                    _ => null
                };
                if (local is not null && tracked.Add(local))
                {
                    added = true;
                }
            }
        }
    }

    // A pointer value read from the tracked pointers: p, p + n, n + p, p - n, (T*)p, &p[i], &*p, c ? p : q
    private static bool IsDerived(ExpressionSyntax expression, HashSet<ISymbol> tracked, SemanticModel model)
    {
        expression = expression.UnwrapParentheses();
        return expression switch
        {
            IdentifierNameSyntax name => model.GetSymbol(name) is { } symbol && tracked.Contains(symbol),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) ||
                                               binary.IsKind(SyntaxKind.SubtractExpression) =>
                model.GetTypeSymbol(binary)?.TypeKind == TypeKind.Pointer &&
                (IsDerived(binary.Left, tracked, model) || IsDerived(binary.Right, tracked, model)),
            CastExpressionSyntax cast => model.GetTypeSymbol(cast)?.TypeKind == TypeKind.Pointer &&
                                         IsDerived(cast.Expression, tracked, model),
            PrefixUnaryExpressionSyntax addressOf when addressOf.IsKind(SyntaxKind.AddressOfExpression) =>
                ElementPointer(addressOf.Operand.UnwrapParentheses()) is { } pointer &&
                IsDerived(pointer, tracked, model),
            ConditionalExpressionSyntax conditional => IsDerived(conditional.WhenTrue, tracked, model) ||
                                                       IsDerived(conditional.WhenFalse, tracked, model),
            _ => false
        };
    }

    // p of p[i] and of *p
    private static ExpressionSyntax? ElementPointer(ExpressionSyntax element) => element switch
    {
        ElementAccessExpressionSyntax access => access.Expression,
        PrefixUnaryExpressionSyntax indirection when indirection.IsKind(SyntaxKind.PointerIndirectionExpression) =>
            indirection.Operand,
        _ => null
    };

    // Whether the use of a tracked local, written as the expression, is one of the reads that the device can do
    private static FixedStringMisuse? CheckUse(ExpressionSyntax use, HashSet<ISymbol> tracked,
        SemanticModel model, HashSet<IParameterSymbol> visiting)
    {
        var escape = new FixedStringMisuse(use, GpuCodeConstraints.FixedStringEscape);
        switch (use.Parent)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return CheckUse(parenthesized, tracked, model, visiting);
            case CastExpressionSyntax cast when model.GetTypeSymbol(cast)?.TypeKind == TypeKind.Pointer:
                return CheckUse(cast, tracked, model, visiting);
            case ElementAccessExpressionSyntax access when access.Expression == use:
                return CheckElement(access, tracked, model, visiting);
            case PrefixUnaryExpressionSyntax indirection when indirection.IsKind(SyntaxKind.PointerIndirectionExpression):
                return CheckElement(indirection, tracked, model, visiting);
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) ||
                                                    binary.IsKind(SyntaxKind.SubtractExpression):
                // A pointer plus a number is a pointer; the difference of two pointers is a number
                return model.GetTypeSymbol(binary)?.TypeKind == TypeKind.Pointer
                    ? CheckUse(binary, tracked, model, visiting)
                    : null;
            case BinaryExpressionSyntax comparison when IsComparison(comparison):
                return null;
            case ConditionalExpressionSyntax conditional when conditional.Condition != use:
                return CheckUse(conditional, tracked, model, visiting);
            case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax }:
                // The local that the pointer is given to is tracked, and every use of it is checked as well
                return null;
            case ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.None } argument:
                // A callee of the compilation that only reads the parameter (checked by the same rules) may take it
                return model.GetSafeOperation(argument) is IArgumentOperation { Parameter: { } parameter } &&
                       OnlyReads(parameter, model, visiting)
                    ? null
                    : escape;
            case AssignmentExpressionSyntax assignment when assignment.Right == use:
                return assignment.Left.UnwrapParentheses() is IdentifierNameSyntax target &&
                       model.GetSymbol(target) is { } local && tracked.Contains(local)
                    ? null
                    : escape;
            case AssignmentExpressionSyntax assignment when assignment.Left == use &&
                                                            (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
                                                             assignment.IsKind(SyntaxKind.AddAssignmentExpression) ||
                                                             assignment.IsKind(SyntaxKind.SubtractAssignmentExpression)):
                // q = ...; q += n; the pointer moves, and what it is given is checked where it is written
                return null;
            case PrefixUnaryExpressionSyntax step when step.IsKind(SyntaxKind.PreIncrementExpression) ||
                                                       step.IsKind(SyntaxKind.PreDecrementExpression):
            case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) ||
                                                           postfix.IsKind(SyntaxKind.PostDecrementExpression):
                return null;
            default:
                return escape;
        }
    }

    // Whether the callee of the parameter, a method or local function with a body in the compilation, only reads it
    private static bool OnlyReads(IParameterSymbol parameter, SemanticModel model, HashSet<IParameterSymbol> visiting)
    {
        if (parameter.Type.TypeKind != TypeKind.Pointer ||
            parameter.ContainingSymbol is not IMethodSymbol
            {
                MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction,
                IsVirtual: false,
                IsAbstract: false,
                IsExtern: false,
                IsOverride: false
            } method ||
            method.DeclaringSyntaxReferences is not [var reference] ||
            reference.GetSyntax() is not (MethodDeclarationSyntax or LocalFunctionStatementSyntax) ||
            !model.Compilation.ContainsSyntaxTree(reference.SyntaxTree))
        {
            return false;
        }

        // A recursive call is assumed to read, and the first visit decides
        if (!visiting.Add((IParameterSymbol)parameter.OriginalDefinition))
        {
            return true;
        }

        var calleeModel = model.Compilation.GetSemanticModel(reference.SyntaxTree);
        return FindMisuse(reference.GetSyntax(), parameter, calleeModel, visiting) is null;
    }

    // The element that a read-position pointer expression designates (p[i], *p) is only read
    private static FixedStringMisuse? CheckElement(ExpressionSyntax element, HashSet<ISymbol> tracked,
        SemanticModel model, HashSet<IParameterSymbol> visiting)
    {
        var node = element;
        while (node.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            node = parenthesized;
        }

        switch (node.Parent)
        {
            case AssignmentExpressionSyntax assignment when assignment.Left == node:
                return new FixedStringMisuse(assignment, GpuCodeConstraints.FixedStringWrite);
            case PrefixUnaryExpressionSyntax step when step.IsKind(SyntaxKind.PreIncrementExpression) ||
                                                       step.IsKind(SyntaxKind.PreDecrementExpression):
            case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) ||
                                                           postfix.IsKind(SyntaxKind.PostDecrementExpression):
                return new FixedStringMisuse(node.Parent, GpuCodeConstraints.FixedStringWrite);
            case PrefixUnaryExpressionSyntax addressOf when addressOf.IsKind(SyntaxKind.AddressOfExpression):
                // &p[i] is a pointer derived from p, and every use of it is checked as one
                return CheckUse(addressOf, tracked, model, visiting);
            case ArgumentSyntax { RefKindKeyword.RawKind: not (int)SyntaxKind.None } argument:
                return new FixedStringMisuse(argument, GpuCodeConstraints.FixedStringWrite);
            case RefExpressionSyntax reference:
                return new FixedStringMisuse(reference, GpuCodeConstraints.FixedStringWrite);
            case ArgumentSyntax { Parent: TupleExpressionSyntax tuple } when FindDeconstruction(tuple) is { } assignment:
                return new FixedStringMisuse(assignment, GpuCodeConstraints.FixedStringWrite);
            default:
                return null;
        }
    }

    // The assignment (a, b) = ... or ((a, b), c) = ... whose left side holds the tuple, or null
    private static AssignmentExpressionSyntax? FindDeconstruction(TupleExpressionSyntax tuple)
    {
        SyntaxNode node = tuple;
        while (node.Parent is ArgumentSyntax { Parent: TupleExpressionSyntax outer })
        {
            node = outer;
        }

        return node.Parent is AssignmentExpressionSyntax assignment && assignment.Left == node ? assignment : null;
    }

    private static bool IsComparison(BinaryExpressionSyntax binary) =>
        binary.Kind() is SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression or SyntaxKind.LessThanExpression
            or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression
            or SyntaxKind.GreaterThanOrEqualExpression;
}
