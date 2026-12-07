namespace Kassyi.GSharp.Compiler.Instantiation;

/// <summary>
/// The kernels and device functions that G# does not compile as they are written because they are async, or hold an
/// async local function, lambda or anonymous method: the builder of the task type is never run, and no copy of the
/// body (native, CUDA, managed, state machine, stack form) can give the value that C# gives.
/// </summary>
/// <remarks>
/// The generator, the analyzer and the managed path ask <see cref="IsLeftOut"/>, so the answer is one. A method that
/// is left out gets GSH0046 at each place <see cref="FindLocations"/> names and an <c>#error</c> in both dialects
/// (<see cref="DeviceMethodResults.LeftOutAsync"/>); no copy is written, so a <c>#pragma</c> that hides the diagnostic
/// does not bring back a function without a return value. Lowering an async function without <c>await</c> through its
/// builder is #2588 (Lower await-less async device functions through their AsyncMethodBuilder); until it exists the
/// form is an error, as the builder's generic <c>Start&lt;TStateMachine&gt;</c> cannot be translated yet.
/// </remarks>
internal static class AsyncDefinitions
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_leftOut = new();

    /// <summary>
    /// Whether <paramref name="method"/> is a kernel or a device function that is left out: its declaration, or an
    /// anonymous function or local function in its body, has the <c>async</c> modifier. A partial method is read from
    /// its implementing declaration, and only the syntax is read: the symbol of a method from metadata is never async.
    /// </summary>
    public static bool IsLeftOut(IMethodSymbol method, Compilation compilation)
    {
        var definition = method.OriginalDefinition;
        if (!GpuExecutionSpace.IsGpuFunction(definition))
        {
            return false;
        }

        var answers = s_leftOut.For(compilation);
        if (!answers.TryGetValue(definition, out var leftOut))
        {
            leftOut = TryGetDeclaration(definition, out var declaration) && HasAsync(declaration);
            answers.TryAdd(definition, leftOut);
        }

        return leftOut;
    }

    /// <summary>
    /// Whether <paramref name="declaration"/> itself is async, without a symbol: the question of a declaration that
    /// has none.
    /// </summary>
    public static bool HasAsync(MethodDeclarationSyntax declaration) =>
        declaration.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
        declaration.DescendantNodes()
            .AsStackEnumerable()
            .Any(IsAsyncFunction);

    /// <summary>
    /// Where GSH0046 is reported for the left-out <paramref name="method"/>: the name of the method or local function,
    /// the <c>async</c> keyword of a lambda or anonymous method.
    /// </summary>
    public static ImmutableArray<Location> FindLocations(IMethodSymbol method)
    {
        if (!TryGetDeclaration(method.OriginalDefinition, out var declaration))
        {
            return [];
        }

        var locations = ImmutableArray.CreateBuilder<Location>();
        if (declaration.Modifiers.Any(SyntaxKind.AsyncKeyword))
        {
            locations.Add(declaration.Identifier.GetLocation());
        }

        declaration.DescendantNodes()
            .AsStackEnumerable()
            .Where(IsAsyncFunction)
            .Do(locations, static (node, found) => found.Add(GetLocation(node)));
        return locations.ToImmutable();
    }

    /// <summary>The failures of the left-out <paramref name="method"/>, one for each of <see cref="FindLocations"/>.</summary>
    public static ImmutableArray<TranspileFailure> CreateFailures(IMethodSymbol method)
    {
        var failures = ImmutableArray.CreateBuilder<TranspileFailure>();
        FindLocations(method)
            .AsStackEnumerable()
            .Select(static location => new TranspileFailure(GSharpDiagnostics.AsyncYieldInKernelProhibited, location, []))
            .AddTo(failures);
        return failures.ToImmutable();
    }

    // For the defining part of a partial method, the implementing declaration, which has the modifiers and the body
    private static bool TryGetDeclaration(IMethodSymbol definition,
        [NotNullWhen(true)] out MethodDeclarationSyntax? declaration) =>
        definition.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out declaration);

    // An async local function, lambda or anonymous method
    private static bool IsAsyncFunction(SyntaxNode node) =>
        node switch
        {
            LocalFunctionStatementSyntax local => local.Modifiers.Any(SyntaxKind.AsyncKeyword),
            AnonymousFunctionExpressionSyntax function => function.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword),
            _ => false,
        };

    private static Location GetLocation(SyntaxNode node) =>
        node switch
        {
            LocalFunctionStatementSyntax local => local.Identifier.GetLocation(),
            AnonymousFunctionExpressionSyntax function => function.AsyncKeyword.GetLocation(),
            _ => node.GetLocation(),
        };
}
