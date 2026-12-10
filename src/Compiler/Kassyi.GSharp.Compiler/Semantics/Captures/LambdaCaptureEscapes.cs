using Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.StackArrays;

namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Decides which variables a lambda or a local function that is converted to a delegate captures by value (GSH0127).
/// </summary>
/// <remarks>
/// <para>
/// C# keeps a captured variable on the heap as long as a delegate refers to it, and a scope that runs again (a loop
/// body, an iteration of a <c>foreach</c>) makes a new variable each time. G# emits a C++ closure that refers to the
/// C++ variable by reference (<c>[&amp;]</c>), which ends with its scope. A closure that stays inside the scope of
/// everything it captures is the same as in C#. A closure that is kept where it outlives a captured variable
/// (<see cref="StackArrayEscapeAnalysis"/> finds those, as it finds a stack array that outlives its scope) is copied
/// when the variable cannot differ from the copy: nothing writes it after its declaration, or every write is before the
/// closure is made and the closure is made once for each instance of the variable. A variable that can differ cannot be
/// copied and cannot be left by reference: GSH0127.
/// </para>
/// <para>
/// Roslyn does the same split: <c>ClosureConversion</c> gives a scope that holds captured variables an environment
/// object for each time it is entered, and keeps a struct environment, passed by reference, for a local function that
/// is never converted to a delegate.
/// </para>
/// </remarks>
internal static class LambdaCaptureEscapes
{
    private static readonly ConditionalWeakTable<
        Compilation, ConcurrentDictionary<SyntaxNode, Lazy<LambdaCapturePlanSet>>> s_plans = new();

    /// <summary>
    /// The member (method, constructor, accessor, ...) around <paramref name="function"/>, whose body is analyzed as a
    /// whole, or null for a lambda outside a member body.
    /// </summary>
    public static SyntaxNode? FindRoot(SyntaxNode function)
    {
        foreach (var ancestor in function.Ancestors())
        {
            if (BodyOf(ancestor) is { } body)
            {
                return body;
            }

            if (ancestor is ArrowExpressionClauseSyntax
                {
                    Parent: PropertyDeclarationSyntax or IndexerDeclarationSyntax
                } arrow)
            {
                return arrow;
            }
        }

        return null;
    }

    /// <summary>
    /// The body of a method, constructor, operator or accessor, which <see cref="Analyze"/> takes as a whole; null for
    /// any other node. Every member kind that has a body is analyzed, and so is reported (GSH0127).
    /// </summary>
    public static SyntaxNode? BodyOf(SyntaxNode member) => member switch
    {
        BaseMethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody,
        AccessorDeclarationSyntax accessor => (SyntaxNode?)accessor.Body ?? accessor.ExpressionBody,
        _ => null
    };

    /// <summary>The plan set of the member body <paramref name="root"/> (see <see cref="FindRoot"/>).</summary>
    public static LambdaCapturePlanSet Analyze(SyntaxNode root, Compilation compilation)
    {
        var plans = s_plans.GetValue(
            compilation, static _ => new ConcurrentDictionary<SyntaxNode, Lazy<LambdaCapturePlanSet>>());
        if (plans.TryGetValue(root, out var known))
        {
            return known.Value;
        }

        // The plan of a body is computed by one thread: it reads the Gatherer of the shared stack array analysis, which
        // keeps caches that are not safe to share, and a concurrent dictionary may run a factory twice
        return plans.GetOrAdd(root, body => new Lazy<LambdaCapturePlanSet>(() => AnalyzeCore(body, compilation))).Value;
    }

    private static LambdaCapturePlanSet AnalyzeCore(SyntaxNode root, Compilation compilation)
    {
        if (!HasFunction(root))
        {
            return LambdaCapturePlanSet.Empty;
        }

        var model = compilation.GetCachedSemanticModel(root.SyntaxTree);
        var analysis = StackArrayEscapeAnalysis.Analyze(root, compilation);
        var findings = ImmutableArray.CreateBuilder<CaptureFinding>();
        var copies = ImmutableArray.CreateBuilder<CaptureCopy>();
        var byValue = new Dictionary<SyntaxNode, ImmutableArray<ISymbol>.Builder>();
        var escaping = new HashSet<SyntaxNode>();

        foreach (var finding in analysis.Findings)
        {
            if (finding.Captured is not { Variable: { } variable, Function: { } function } captured)
            {
                continue;
            }

            if (variable is IMethodSymbol)
            {
                // The C++ object of a local function. The one of a function that is converted itself is only the scope
                // that its closure outlives; the one of a function that the closure calls is copied, and what that
                // function captures is judged as a capture of the closure (ViaLocalFunction). One that a called
                // function calls is not copied: the copy of the called function refers to it
                var isOwnObject = function is LocalFunctionStatementSyntax declaration &&
                                  model.GetDeclaredSymbol(declaration) is { } own &&
                                  SymbolEqualityComparer.Default.Equals(own, variable);
                escaping.Add(function);
                if (captured.ViaLocalFunction)
                {
                    findings.Add(new CaptureFinding(finding.Node, variable, function, finding.Holder,
                        CaptureEscapeReason.LocalFunction));
                }
                else if (!isOwnObject)
                {
                    AddByValue(byValue, function, variable);
                }

                continue;
            }

            var canCopy = !captured.ViaLocalFunction && CanCopy(variable, function, compilation, model);
            if (!captured.ViaLocalFunction && !canCopy &&
                KeptHolderUse.IsCalledOnlyWhileAlive(finding.Holder, finding.Node, CppScopes.InstanceScope(variable),
                    root, model))
            {
                // The closure refers to the variable, and nothing calls it after the variable ended
                continue;
            }

            escaping.Add(function);
            if (captured.ViaLocalFunction)
            {
                findings.Add(new CaptureFinding(finding.Node, variable, function, finding.Holder,
                    CaptureEscapeReason.LocalFunction));
            }
            else if (canCopy)
            {
                AddByValue(byValue, function, variable);
                copies.Add(new CaptureCopy(finding.Node, variable, finding.Holder));
            }
            else
            {
                findings.Add(new CaptureFinding(finding.Node, variable, function, finding.Holder,
                    CaptureEscapeReason.WrittenAfterCapture));
            }
        }

        PassToNestedFunctions(root, analysis.Gatherer, byValue);
        var result = new Dictionary<SyntaxNode, ImmutableArray<ISymbol>>();
        foreach (var entry in byValue)
        {
            result[entry.Key] = [.. entry.Value];
        }

        return new LambdaCapturePlanSet(result, escaping, findings.ToImmutable(), copies.ToImmutable());
    }

    private static bool HasFunction(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (IsFunction(node))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddByValue(Dictionary<SyntaxNode, ImmutableArray<ISymbol>.Builder> byValue, SyntaxNode function,
        ISymbol variable)
    {
        if (!byValue.TryGetValue(function, out var variables))
        {
            variables = ImmutableArray.CreateBuilder<ISymbol>();
            byValue.Add(function, variables);
        }

        foreach (var existing in variables)
        {
            if (SymbolEqualityComparer.Default.Equals(existing, variable))
            {
                return;
            }
        }

        variables.Add(variable);
    }

    // A function inside a closure that copies a variable reads the closure's copy: the inner closure copies it as well,
    // so that it does not refer to the copy by reference when the outer closure is copied or destroyed
    private static void PassToNestedFunctions(
        SyntaxNode root, StorageGatherer gatherer, Dictionary<SyntaxNode, ImmutableArray<ISymbol>.Builder> byValue)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (!IsFunction(node))
            {
                continue;
            }

            var captures = gatherer.CapturesOf(node);
            foreach (var ancestor in node.Ancestors())
            {
                if (!IsFunction(ancestor) ||
                    !byValue.TryGetValue(ancestor, out var outerVariables))
                {
                    continue;
                }

                foreach (var variable in outerVariables.ToArray())
                {
                    if (variable is not IMethodSymbol &&
                        captures.AsStackEnumerable()
                            .Any(variable, static (c, v) => SymbolEqualityComparer.Default.Equals(c.Symbol, v)))
                    {
                        AddByValue(byValue, node, variable);
                    }
                }
            }
        }
    }

    // Whether a copy of the variable made when the closure is made is the variable for as long as the closure lives
    private static bool CanCopy(ISymbol variable, SyntaxNode function, Compilation compilation, SemanticModel model)
    {
        if (variable is ILocalSymbol { IsRef: true } or IParameterSymbol { RefKind: not RefKind.None })
        {
            return false;
        }

        // A stack array is C++ storage that a copy would duplicate (GSH0091 reports one that outlives its scope)
        if (variable is ILocalSymbol local && StackArrayLocals.IsStackArray(local, out _))
        {
            return false;
        }

        var changes = VariableWrites.FindChanges(variable, compilation);
        if (!changes.Any && !IsRedeclaredByJump(variable))
        {
            return true;
        }

        return !changes.IsUnknown && IsFrozenWhenCaptured(variable, function, changes.Nodes, model);
    }

    // Whether the variable is written only before the closure is made, once for each instance of the variable
    private static bool IsFrozenWhenCaptured(
        ISymbol variable, SyntaxNode function, ImmutableArray<SyntaxNode> changes, SemanticModel model)
    {
        if (variable is ILocalSymbol local && IsUsingVariable(local))
        {
            return false;
        }

        if (FindCreation(function, model) is not { } creation || CppScopes.InstanceScope(variable) is not { } scope)
        {
            return false;
        }

        // Every change is a statement of the member itself, not of a function, that ends before the closure is made
        foreach (var change in changes)
        {
            if (change.Ancestors().AsStackEnumerable().Any(IsFunction) ||
                change.AncestorsAndSelf()
                    .AsStackEnumerable()
                    .FirstOrDefault(static a => a is StatementSyntax) is not StatementSyntax statement ||
                statement.Span.End > creation.SpanStart)
            {
                return false;
            }
        }

        // The closure is made once for each instance of the variable: no loop around it inside the scope of one
        // instance, a function around it that the variable is declared in, and no label or goto case that runs a write
        // again after it
        foreach (var ancestor in function.Ancestors())
        {
            if (ancestor == scope)
            {
                if (IsLoop(scope))
                {
                    return false;
                }

                break;
            }

            if (IsLoop(ancestor) ||
                (IsFunction(ancestor) &&
                 !ancestor.Span.Contains(variable.DeclaringSyntaxReferences[0].Span)))
            {
                return false;
            }
        }

        return !HasJump(scope) && !IsReferenceTaken(variable, scope, model);
    }

    // The statement in front of which the C++ closure is made, and so copies: the statement of a lambda, and the
    // statement that a local function is written in front of, which is the first one that uses it when C# lets that be
    // above the declaration
    private static StatementSyntax? FindCreation(SyntaxNode function, SemanticModel model) =>
        function is LocalFunctionStatementSyntax localFunction
            ? LocalFunctionWriteOrder.WrittenBefore(localFunction, model)
            : function.AncestorsAndSelf()
                .AsStackEnumerable()
                .FirstOrDefault(static a => a is StatementSyntax) as StatementSyntax;

    internal static bool IsFunction(SyntaxNode node) =>
        node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax;

    private static bool IsGotoCase(SyntaxNode node) =>
        node is GotoStatementSyntax
        {
            RawKind: (int)SyntaxKind.GotoCaseStatement or (int)SyntaxKind.GotoDefaultStatement
        };

    private static bool IsLoop(SyntaxNode node) =>
        node is ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax or CommonForEachStatementSyntax;

    private static bool IsUsingVariable(ILocalSymbol local) =>
        local.DeclaringSyntaxReferences.Length > 0 &&
        local.DeclaringSyntaxReferences[0].GetSyntax() is VariableDeclaratorSyntax
        {
            Parent: VariableDeclarationSyntax declaration
        } &&
        declaration.Parent is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 } or UsingStatementSyntax;

    // A label or a goto case in the scope can run a statement again, after the closure is made
    private static bool HasJump(SyntaxNode scope)
    {
        foreach (var node in scope.DescendantNodes(static n => !IsFunction(n)))
        {
            if (node is LabeledStatementSyntax || IsGotoCase(node))
            {
                return true;
            }
        }

        return false;
    }

    // A reference taken with in (an explicit in argument, or the implicit one of an in parameter) can be written
    // through after the closure is made, by a callee that returns the reference. The other references (ref locals, ref
    // arguments, ref fields) are changes of the variable that VariableWrites follows: a write through a ref local is a
    // write to the variable, and a reference that leaves the places it follows makes the variable changed
    private static bool IsReferenceTaken(ISymbol variable, SyntaxNode scope, SemanticModel model)
    {
        foreach (var node in scope.DescendantNodes())
        {
            if (node is not ArgumentSyntax { Expression: IdentifierNameSyntax name } argument ||
                name.Identifier.ValueText != variable.Name ||
                !model.GetSymbol(name).IsEqualTo(variable))
            {
                continue;
            }

            if (argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword))
            {
                return true;
            }

            if (argument.Parent?.Parent is InvocationExpressionSyntax call &&
                model.GetSymbol(call) is IMethodSymbol method &&
                call.ArgumentList.Arguments.IndexOf(argument) is var index and >= 0 &&
                    index < method.Parameters.Length &&
                method.Parameters[index].RefKind is RefKind.In or RefKind.RefReadOnlyParameter)
            {
                return true;
            }
        }

        return false;
    }

    // Whether a jump to a label before the declaration (or to a label of the statement that holds it) runs the
    // declaration again: the same C# variable is initialized again, and a closure that was made before sees the new
    // value
    private static bool IsRedeclaredByJump(ISymbol variable)
    {
        if (variable.DeclaringSyntaxReferences.Length == 0)
        {
            return true;
        }

        var declaration = variable.DeclaringSyntaxReferences[0].GetSyntax();
        foreach (var ancestor in declaration.Ancestors())
        {
            if (IsFunction(ancestor) || ancestor is BaseMethodDeclarationSyntax)
            {
                break;
            }

            if (ancestor is BlockSyntax or SwitchSectionSyntax or SwitchStatementSyntax)
            {
                foreach (var node in ancestor.DescendantNodes(static n => !IsFunction(n)))
                {
                    if ((node is LabeledStatementSyntax label && label.SpanStart <= declaration.SpanStart) ||
                        (ancestor is SwitchStatementSyntax && IsGotoCase(node)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
