namespace Kassyi.GSharp.Compiler.Transpiler.Helpers;

/// <summary>
/// The plan of what a C++ lambda expression must capture: default reference capture <c>[&amp;]</c>,
/// plus state machine context or suspending call root by value when referenced in the body, and the variables that
/// the closure copies (<see cref="ByValue"/>).
/// </summary>
/// <param name="CapturesContext">
/// Whether the lambda body references <see cref="GSharpInternalNames.StateMachine.Context"/>.
/// </param>
/// <param name="CapturesRoot">
/// Whether the lambda body references <see cref="GSharpInternalNames.SuspendingCall.Root"/>.
/// </param>
/// <param name="KeptPastScope">
/// Whether the closure is kept where it outlives a scope that holds C++ objects it refers to, so that what it refers to
/// must not be held by reference through another closure (the forwarders of a group of local functions).
/// </param>
/// <param name="ByValue">
/// The names, as the body writes them, of the variables that the closure copies when it is made
/// (<see cref="LambdaCaptureEscapes"/>); the copy is read-only in C#, but the C++ closure is <c>mutable</c> because G#
/// passes a non-const reference or pointer to a copy that a call, a readonly member or an element write takes.
/// </param>
internal readonly record struct LambdaCapturePlan(
    bool CapturesContext,
    bool CapturesRoot,
    ImmutableArray<CppName> ByValue = default,
    bool KeptPastScope = false)
{
    /// <summary>Whether the closure copies variables, so that it is written <c>mutable</c>.</summary>
    public bool CopiesVariables => !ByValue.IsDefaultOrEmpty;
}

/// <summary>
/// Plans and emits C++ lambda capture clauses.
/// </summary>
/// <remarks>
/// <para>
/// On the native CPU state machine path, <c>__gsharp_ctx</c> is passed as a pointer parameter to state functions.
/// When a lambda or local function is stored in a delegate variable that is live across a barrier, default reference
/// capture <c>[&amp;]</c> would capture the state function's stack parameter by reference, leading to undefined
/// behavior (dangling stack reference) when invoked in a subsequent state. Capturing the pointer by value
/// (<c>[&amp;, __gsharp_ctx]</c> and/or <c>[&amp;, __gsharp_root]</c>) preserves valid pointer semantics across resumes
/// while capturing all other locals by reference.
/// </para>
/// </remarks>
internal static class LambdaCapture
{
    private const string DefaultCapture = "[&]";
    private const string ContextCapture = "[&, " + GSharpInternalNames.StateMachine.Context + "]";
    private const string RootCapture = "[&, " + GSharpInternalNames.SuspendingCall.Root + "]";
    private const string BothCapture =
        "[&, " + GSharpInternalNames.StateMachine.Context + ", " + GSharpInternalNames.SuspendingCall.Root + "]";

    /// <summary>
    /// Creates a capture plan by inspecting identifiers in the lambda or local function body.
    /// </summary>
    /// <param name="body">The lowered body syntax node, or <see langword="null"/>.</param>
    /// <returns>A <see cref="LambdaCapturePlan"/> recording whether context or root is referenced.</returns>
    public static LambdaCapturePlan Create(SyntaxNode? body)
    {
        if (body == null)
        {
            return default;
        }

        var capturesContext = false;
        var capturesRoot = false;

        var enumerator = body.DescendantNodes()
            .AsStackEnumerable()
            .OfType<IdentifierNameSyntax>()
            .Enumerator;

        while (enumerator.TryGetNext(out var id))
        {
            var text = id.Identifier.ValueText;
            if (text == GSharpInternalNames.StateMachine.Context)
            {
                capturesContext = true;
                if (capturesRoot)
                {
                    break;
                }
            }
            else if (text == GSharpInternalNames.SuspendingCall.Root)
            {
                capturesRoot = true;
                if (capturesContext)
                {
                    break;
                }
            }
        }

        return new LambdaCapturePlan(capturesContext, capturesRoot);
    }

    /// <summary>
    /// Creates the capture plan of the lambda or local function <paramref name="function"/> (a node of the tree that is
    /// transpiled): <see cref="Create(SyntaxNode?)"/> and the variables that the closure copies.
    /// </summary>
    internal static LambdaCapturePlan Create(
        SyntaxNode function, BlockSyntax? block, ExpressionSyntax? expressionBody, ref TranspileContext context)
    {
        var plan = Create(block, expressionBody);
        var body = block ?? (SyntaxNode?)expressionBody;
        var model = context.Query.SemanticModel;
        if (body == null ||
            !model.TryGetOriginalNode(function, out var original, out var originalModel) ||
            original is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax) ||
            LambdaCaptureEscapes.FindRoot(original) is not { } root)
        {
            return plan;
        }

        var planSet = LambdaCaptureEscapes.Analyze(root, originalModel.Compilation);
        return plan with
        {
            ByValue = FindByValueNames(planSet.GetByValue(original), body, model, context.Emitter.Dialect),
            KeptPastScope = planSet.Escapes(original)
        };
    }

    // The names that the body writes for the variables that the closure copies
    private static ImmutableArray<CppName> FindByValueNames(
        ImmutableArray<ISymbol> copied,
        SyntaxNode body,
        SemanticModel model,
        ITranspilerDialect dialect)
    {
        if (copied.IsDefaultOrEmpty)
        {
            return default;
        }

        var names = ImmutableArray.CreateBuilder<CppName>();
        foreach (var node in body.DescendantNodesAndSelf())
        {
            if (node is IdentifierNameSyntax identifier &&
                model.GetSymbol(identifier) is { } symbol &&
                copied.AsStackEnumerable().Any(symbol, static (c, s) => SymbolEqualityComparer.Default.Equals(c, s)))
            {
                var name = CppNameResolver.Resolve(symbol, identifier.Identifier.ValueText, dialect,
                    LoweringIdentity.GetRegion(identifier));
                if (!names.AsStackEnumerable().Any(name, static (n, candidate) => IsSameName(n, candidate)))
                {
                    names.Add(name);
                }
            }
        }

        return names.Count == 0 ? default : names.ToImmutable();
    }

    private static bool IsSameName(in CppName x, in CppName y) =>
        x.Kind == y.Kind && x.Ordinal == y.Ordinal && x.Region == y.Region && x.Name == y.Name;

    /// <summary>
    /// Creates a capture plan from either a block or an expression body.
    /// </summary>
    /// <param name="block">The block body, or <see langword="null"/>.</param>
    /// <param name="expressionBody">The expression body, or <see langword="null"/>.</param>
    /// <returns>A <see cref="LambdaCapturePlan"/> recording whether context or root is referenced.</returns>
    public static LambdaCapturePlan Create(BlockSyntax? block, ExpressionSyntax? expressionBody) =>
        Create(block ?? (SyntaxNode?)expressionBody);

    // [&]
    // [&, __gsharp_ctx]
    // [&, __gsharp_root]
    // [&, __gsharp_ctx, __gsharp_root]
    /// <summary>
    /// Emits the C++ lambda capture clause to the specified writer.
    /// </summary>
    /// <param name="writer">The output writer.</param>
    /// <param name="plan">The capture plan.</param>
    public static void Append(SourceWriter writer, in LambdaCapturePlan plan)
    {
        if (plan.CopiesVariables)
        {
            // [&, <ctx>, <root>, <copied variables>]
            writer.Append("[&");
            writer.AppendIf(plan.CapturesContext, ", " + GSharpInternalNames.StateMachine.Context);
            writer.AppendIf(plan.CapturesRoot, ", " + GSharpInternalNames.SuspendingCall.Root);
            foreach (var name in plan.ByValue)
            {
                writer.Append(", ");
                writer.AppendCppName(name);
            }

            writer.Append(']');
        }
        else if (plan.CapturesContext && plan.CapturesRoot)
        {
            writer.Append(BothCapture);
        }
        else if (plan.CapturesContext)
        {
            writer.Append(ContextCapture);
        }
        else if (plan.CapturesRoot)
        {
            writer.Append(RootCapture);
        }
        else
        {
            writer.Append(DefaultCapture);
        }
    }

    /// <summary>
    /// Emits what follows the parameter list of a closure that copies variables: <c>mutable</c>, so that the copies can
    /// be passed as the non-const references and pointers that G# writes for a call or an element write.
    /// </summary>
    public static void AppendSpecifiers(SourceWriter writer, in LambdaCapturePlan plan) =>
        writer.AppendIf(plan.CopiesVariables, " mutable");
}
