namespace Kassyi.GSharp.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>
/// The GSH0091 analysis of one method body, the only type <see cref="StackArrayEscapeRule"/> calls: collects the
/// declarations, assignments, calls and returns, propagates to each local the storages it may point into until nothing
/// changes, and returns the uses that let a storage outlive its scope.
/// </summary>
/// <remarks>
/// A lambda or local function converted to a delegate refers to the C++ variables that it captures by reference
/// (<see cref="Storage.IsCaptured"/>), so a delegate stored where it outlives such a variable is a use as well. The
/// findings of captured variables go to <see cref="Semantics.LambdaCaptureEscapes"/>, which decides whether the capture
/// can be by value; <see cref="StackArrayEscapeRule"/> reports the stack arrays only.
/// </remarks>
internal sealed class StackArrayEscapeAnalysis
{
    // One analysis for each body of a compilation: the GSH0091 rule and the capture analysis of GSH0127 read the same
    // one
    private static readonly ConditionalWeakTable<
        Compilation, ConcurrentDictionary<SyntaxNode, StackArrayEscapeAnalysis>> s_analyses = new();

    private readonly SemanticModel _model;
    private SyntaxNode? _root;

    // The storages that a local or a value parameter may point into
    private readonly Dictionary<ISymbol, ImmutableArray<Storage>.Builder> _held = new(SymbolEqualityComparer.Default);
    private readonly StorageGatherer _gatherer;

    // The functions that capture each local or parameter, and the locals whose reference or address is taken: a
    // delegate kept in one of them is not known to stay where it is
    private readonly Dictionary<ISymbol, ImmutableArray<SyntaxNode>.Builder> _capturedBy =
        new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> _referenceTaken = new(SymbolEqualityComparer.Default);
    private readonly ImmutableArray<VariableDeclaratorSyntax>.Builder _declarations = ImmutableArray.CreateBuilder<VariableDeclaratorSyntax>();
    private readonly ImmutableArray<AssignmentExpressionSyntax>.Builder _assignments = ImmutableArray.CreateBuilder<AssignmentExpressionSyntax>();
    private readonly ImmutableArray<ArgumentListSyntax>.Builder _callsWithReferences = ImmutableArray.CreateBuilder<ArgumentListSyntax>();
    private readonly ImmutableArray<InvocationExpressionSyntax>.Builder _calls = ImmutableArray.CreateBuilder<InvocationExpressionSyntax>();
    private readonly ImmutableArray<ExpressionSyntax>.Builder _returns = ImmutableArray.CreateBuilder<ExpressionSyntax>();

    public StackArrayEscapeAnalysis(SemanticModel model)
    {
        _model = model;
        _gatherer = new StorageGatherer(model, _held);
    }

    /// <summary>What each lambda or local function of the analyzed body captures.</summary>
    public StorageGatherer Gatherer => _gatherer;

    /// <summary>The uses that let a storage outlive its scope, found by <see cref="Analyze"/>.</summary>
    public ImmutableArray<Finding> Findings { get; private set; }

    /// <summary>
    /// The analysis of <paramref name="body"/>, run once for the compilation. <see cref="Findings"/> can be read from
    /// any thread; the <see cref="Gatherer"/> keeps a cache that is not safe to share, so one caller (the capture plan
    /// of the body, <see cref="Semantics.LambdaCaptureEscapes"/>) reads it.
    /// </summary>
    public static StackArrayEscapeAnalysis Analyze(SyntaxNode body, Compilation compilation)
    {
        var analyses = s_analyses.GetValue(
            compilation, static _ => new ConcurrentDictionary<SyntaxNode, StackArrayEscapeAnalysis>());
        return analyses.GetOrAdd(
            body,
            root =>
            {
                var analysis = new StackArrayEscapeAnalysis(compilation.GetCachedSemanticModel(root.SyntaxTree));
                analysis.Findings = analysis.Run(root);
                return analysis;
            });
    }

    private ImmutableArray<Finding> Run(SyntaxNode body)
    {
        _root = body;
        Collect(body);
        Propagate();

        var findings = ImmutableArray.CreateBuilder<Finding>();
        foreach (var assignment in _assignments)
        {
            CheckAssignment(assignment, findings);
        }

        foreach (var arguments in _callsWithReferences)
        {
            CheckCall(arguments, findings);
        }

        foreach (var value in _returns)
        {
            var storages = _gatherer.StorageOf(value);
            foreach (var stackArray in storages)
            {
                if (!stackArray.IsCaptured && (!stackArray.ViaClosure || ReturnLeavesStackArray(value, stackArray)))
                {
                    findings.Add(new Finding(value, stackArray.Name, StackArrayEscapeRule.Returned));
                    break;
                }
            }

            foreach (var captured in storages)
            {
                if (captured.IsCaptured && ReturnLeavesVariable(value, captured))
                {
                    findings.Add(new Finding(value, captured.Name, StackArrayEscapeRule.Returned, captured));
                }
            }
        }

        findings.Sort(static (x, y) => x.Node.SpanStart.CompareTo(y.Node.SpanStart));
        return findings.ToImmutable();
    }

    private void Collect(SyntaxNode body)
    {
        if (body is ArrowExpressionClauseSyntax arrow)
        {
            _returns.Add(arrow.Expression);
        }

        foreach (var node in body.DescendantNodes())
        {
            RegisterCaptureAndReferences(node);
            switch (node)
            {
                case VariableDeclaratorSyntax { Initializer: not null } declarator:
                    _declarations.Add(declarator);
                    break;
                // A member of an object initializer is part of the value it initializes (StorageGatherer)
                case AssignmentExpressionSyntax { Parent: not InitializerExpressionSyntax } assignment:
                    _assignments.Add(assignment);
                    break;
                case ArgumentListSyntax arguments when arguments.Arguments
                    .AsStackEnumerable()
                    .Any(static a => a.RefKindKeyword.IsKind(SyntaxKind.RefKeyword, SyntaxKind.OutKeyword)):
                    _callsWithReferences.Add(arguments);
                    break;
                case ReturnStatementSyntax { Expression: { } value }:
                    _returns.Add(value);
                    break;
                case InvocationExpressionSyntax invocation:
                    _calls.Add(invocation);
                    break;
                case ArrowExpressionClauseSyntax { Parent: LocalFunctionStatementSyntax } localArrow:
                    _returns.Add(localArrow.Expression);
                    break;
                case AnonymousFunctionExpressionSyntax { ExpressionBody: { } lambdaValue }:
                    _returns.Add(lambdaValue);
                    break;
            }
        }
    }

    // The functions that capture a variable, and the variables whose reference or address is taken
    private void RegisterCaptureAndReferences(SyntaxNode node)
    {
        switch (node)
        {
            case AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax:
                foreach (var (symbol, _) in _gatherer.CapturesOf(node))
                {
                    if (!_capturedBy.TryGetValue(symbol, out var functions))
                    {
                        functions = ImmutableArray.CreateBuilder<SyntaxNode>();
                        _capturedBy.Add(symbol, functions);
                    }

                    functions.Add(node);
                }

                break;
            case ArgumentSyntax { RefKindKeyword.RawKind: not 0 } argument:
                AddReferenceTaken(argument.Expression);
                break;
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } addressOf:
                AddReferenceTaken(addressOf.Operand);
                break;
            case RefExpressionSyntax refExpression:
                AddReferenceTaken(refExpression.Expression);
                break;
        }
    }

    private void AddReferenceTaken(ExpressionSyntax expression)
    {
        if (RootLocal(expression) is { } variable)
        {
            _referenceTaken.Add(variable);
        }
    }

    // Spreads the storages through the locals until no local gets a new one
    private void Propagate()
    {
        bool changed;
        do
        {
            changed = false;
            foreach (var declarator in _declarations)
            {
                if (_model.GetDeclaredSymbol(declarator) is ILocalSymbol local &&
                    declarator.Initializer is { } initializer)
                {
                    changed |= AddHeld(local, _gatherer.StorageOf(initializer.Value));
                }
            }

            foreach (var assignment in _assignments)
            {
                foreach (var (target, value) in AssignmentPairs.Pairs(assignment))
                {
                    if (RootLocal(target) is { } local)
                    {
                        changed |= AddHeld(local, _gatherer.StorageOf(value));
                    }
                }
            }

            // The value parameters of a local function or lambda that the method calls hold what the arguments refer to,
            // so that a write to a captured variable in its body is checked like one in the method
            foreach (var invocation in _calls)
            {
                if (_gatherer.CalleeOfLocalCode(invocation) is not { } callee)
                {
                    continue;
                }

                var arguments = invocation.ArgumentList.Arguments;
                for (var i = 0; i < arguments.Count; i++)
                {
                    if (callee.FindParameter(arguments, i) is { RefKind: RefKind.None } parameter)
                    {
                        changed |= AddHeld(parameter, _gatherer.StorageOf(arguments[i].Expression));
                    }
                }
            }

            foreach (var arguments in _callsWithReferences)
            {
                var passed = StoragesOfArguments(arguments, except: null);
                foreach (var argument in arguments.Arguments)
                {
                    if (IsWritableReference(argument) && RootLocal(argument.Expression) is { } local)
                    {
                        changed |= AddHeld(local, passed);
                    }
                }
            }
        }
        while (changed);
    }

    // Adds the storages that local does not hold yet; returns whether a storage was added
    private bool AddHeld(ISymbol local, ImmutableArray<Storage> storages)
    {
        if (storages.Length == 0)
        {
            return false;
        }

        if (!_held.TryGetValue(local, out var held))
        {
            held = ImmutableArray.CreateBuilder<Storage>();
            _held.Add(local, held);
        }

        var added = false;
        foreach (var storage in storages)
        {
            if (!held
                    .AsStackEnumerable()
                    .Any(storage, static (h, s) => s.IsCaptured
                        ? h.IsCaptured && h.Function == s.Function && h.ViaLocalFunction == s.ViaLocalFunction &&
                          SymbolEqualityComparer.Default.Equals(h.Variable, s.Variable)
                        : !h.IsCaptured && h.Scope == s.Scope))
            {
                held.Add(storage);
                added = true;
            }
        }

        return added;
    }

    private void CheckAssignment(AssignmentExpressionSyntax assignment, ImmutableArray<Finding>.Builder findings)
    {
        foreach (var (target, value) in AssignmentPairs.Pairs(assignment))
        {
            AddCapturedFindings(assignment, _gatherer.StorageOf(value), target, findings);
            if (LocalOf(AssignmentPairs.Unwrap(target)) is { } targetLocal && IsStackArrayLocal(targetLocal))
            {
                findings.Add(new Finding(assignment, targetLocal.Name, StackArrayEscapeRule.Reassigned));
                return;
            }

            if (TryFindOutlived(_gatherer.StorageOf(value),
                CppScopes.TargetScope(target, _model, _gatherer), out var storage))
            {
                var reason = LocalOf(AssignmentPairs.Unwrap(target)) is { IsRef: false }
                    ? StackArrayEscapeRule.AssignedToOuterVariable
                    : StackArrayEscapeRule.StoredOutside;
                findings.Add(new Finding(assignment, storage.Name, reason));
                return;
            }
        }
    }

    private void CheckCall(ArgumentListSyntax arguments, ImmutableArray<Finding>.Builder findings)
    {
        foreach (var argument in arguments.Arguments)
        {
            if (!IsWritableReference(argument))
            {
                continue;
            }

            if (_model.GetSymbol(argument.Expression) is ILocalSymbol local && IsStackArrayLocal(local))
            {
                findings.Add(new Finding(argument, local.Name, StackArrayEscapeRule.PassedByReference));
                continue;
            }

            if (!_gatherer.IsCarrier(_gatherer.TypeOf(argument.Expression)))
            {
                continue;
            }

            var passed = StoragesOfArguments(arguments, except: argument);
            AddCapturedFindings(argument, passed, argument.Expression, findings);
            if (TryFindOutlived(passed, CppScopes.TargetScope(argument.Expression, _model, _gatherer), out var storage))
            {
                findings.Add(new Finding(argument, storage.Name, StackArrayEscapeRule.PassedWithLongerLivedReference));
            }
        }
    }

    // What a callee may store into a ref / out argument: any argument that carries a reference
    private ImmutableArray<Storage> StoragesOfArguments(ArgumentListSyntax arguments, ArgumentSyntax? except)
    {
        var storages = ImmutableArray.CreateBuilder<Storage>();
        foreach (var argument in arguments.Arguments)
        {
            if (argument != except && !argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
            {
                _gatherer.Gather(argument.Expression, storages, Carry.Value);
            }
        }

        return storages.ToImmutable();
    }

    // The first storage that a target of the given scope outlives; a null scope is outside the method
    private static bool TryFindOutlived(ImmutableArray<Storage> storages, SyntaxNode? targetScope, out Storage storage)
    {
        foreach (var candidate in storages)
        {
            if (!candidate.IsCaptured &&
                (targetScope == null || CppScopes.IsProperAncestor(targetScope, candidate.Scope)))
            {
                storage = candidate;
                return true;
            }
        }

        storage = default;
        return false;
    }

    // The captured variables of storages that a write to target keeps beyond their scope. The delegate that is written
    // to a local declared inside the scope of the variable stays there, unless something else may read the local after
    // that scope: another function captures it, or its reference is taken (the C++ variable is not known to stay where
    // it is)
    private void AddCapturedFindings(
        SyntaxNode node, ImmutableArray<Storage> storages, SyntaxNode target, ImmutableArray<Finding>.Builder findings)
    {
        var holder = RootLocal(target);
        SyntaxNode? targetScope = null;
        var scopeKnown = false;
        foreach (var storage in storages)
        {
            if (!storage.IsCaptured)
            {
                continue;
            }

            if (!scopeKnown)
            {
                targetScope = CppScopes.TargetScope(target, _model, _gatherer);
                scopeKnown = true;
            }

            // A variable that lives as long as the member is outlived by nothing but a value that leaves the member,
            // which the returns judge: a holder that something else may read stays inside the member as well
            var holderStays = targetScope != null && (storage.Scope == _root || HolderStays(holder, storage));

            if (targetScope == null || !holderStays || CppScopes.IsProperAncestor(targetScope, storage.Scope))
            {
                findings.Add(new Finding(node, storage.Name, StackArrayEscapeRule.AssignedToOuterVariable, storage,
                    holder));
            }
        }
    }

    // Whether the local that keeps a delegate stays where the analysis sees it: no function other than the delegate
    // itself (or one nested in it) captures it, and its reference is not taken
    private bool HolderStays(ISymbol? holder, Storage storage)
    {
        if (holder == null || _referenceTaken.Contains(holder))
        {
            return false;
        }

        if (!_capturedBy.TryGetValue(holder, out var capturers))
        {
            return true;
        }

        foreach (var capturer in capturers)
        {
            if (capturer != storage.Function &&
                (storage.Function == null || !CppScopes.IsProperAncestor(storage.Function, capturer)))
            {
                return false;
            }
        }

        return true;
    }

    // Whether a value returned from the function around it hands out the captured variable of storage: a variable of
    // the method itself, or one the returning lambda or local function declares. A variable declared outside a
    // returning lambda is handed on through the call of that lambda, which is a value like any other
    private bool ReturnLeavesVariable(ExpressionSyntax value, Storage storage)
    {
        var function = value.Ancestors()
            .AsStackEnumerable()
            .FirstOrDefault(static a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
        return function == null ||
               (storage.Variable is { DeclaringSyntaxReferences.Length: > 0 } variable &&
                variable.DeclaringSyntaxReferences[0].SyntaxTree == function.SyntaxTree &&
                function.Span.Contains(variable.DeclaringSyntaxReferences[0].Span));
    }

    // Whether a value returned from the function around it hands out the stack array of storage that a closure
    // captured: an array declared outside the returning lambda or local function is handed on to its caller, which uses
    // it while it lives
    private static bool ReturnLeavesStackArray(ExpressionSyntax value, Storage storage)
    {
        var function = value.Ancestors()
            .AsStackEnumerable()
            .FirstOrDefault(static a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);
        return function == null ||
               (function.SyntaxTree == storage.Scope.SyntaxTree && function.Span.Contains(storage.Scope.Span));
    }

    // The variable that a write to target changes: the local or value parameter itself, or the struct local whose field
    // it is
    private ISymbol? RootLocal(SyntaxNode target)
    {
        var current = AssignmentPairs.Unwrap(target);
        while (current is MemberAccessExpressionSyntax member &&
               _gatherer.TypeOf(member.Expression) is { IsValueType: true })
        {
            current = AssignmentPairs.Unwrap(member.Expression);
        }

        if (LocalOf(current) is { IsRef: false } local)
        {
            return local;
        }

        return _model.GetSymbol(current) is IParameterSymbol { RefKind: RefKind.None } parameter ? parameter : null;
    }

    // The local that a name or a designation stands for
    private ILocalSymbol? LocalOf(SyntaxNode node) => AssignmentPairs.LocalOf(node, _model);

    private static bool IsWritableReference(ArgumentSyntax argument) =>
        argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword, SyntaxKind.OutKeyword);

    // The stack array of an array or span local is a C++ array, which cannot be assigned or passed by reference
    private static bool IsStackArrayLocal(ILocalSymbol local) => StackArrayLocals.IsStackArray(local, out _);
}
