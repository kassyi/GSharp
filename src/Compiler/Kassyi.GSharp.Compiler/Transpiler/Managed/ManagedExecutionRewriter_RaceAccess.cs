namespace Kassyi.GSharp.Compiler.Transpiler;

/// <summary>
/// One access site of a managed body: the place in the user's source of an access that the body reports to a race
/// entry, and what it does. The sites of a body are written as the table that the numbers of its reports index.
/// </summary>
/// <param name="File">The source file name, without its directory.</param>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column.</param>
/// <param name="Kind">What the access does.</param>
internal readonly record struct RaceSiteEntry(string File, int Line, int Column, RaceSiteKind Kind);

internal sealed partial class ManagedExecutionRewriter
{
    // What the report of one node is: its plan and its site number
    private readonly record struct RaceReport(
        RaceLocationPlan? Location,
        RaceAtomicPlan? Atomic,
        int Site,
        RaceVolatilePlan? Volatile = null);

    private readonly List<RaceSiteEntry> _raceSites = [];

    // The ??= assignments whose target reports its read when it is evaluated and its write when the value is assigned:
    // the site number, the type of the target and the local that holds the address, by assignment
    private readonly Dictionary<SyntaxNode, (int Site, ITypeSymbol Type, string Stage)> _coalesceAssignments = [];

    // The simple assignments whose element is stored together with its value (RaceLocationPlan.OrderedStore): the site
    // number and the type of the element, by assignment
    private readonly Dictionary<SyntaxNode, (int Site, ITypeSymbol Type, SpecialType IndexType)> _orderedStores = [];

    /// <summary>The access sites of the body, in the order the rewriter met them: the table its reports index.</summary>
    public ImmutableArray<RaceSiteEntry> RaceSites => [.. _raceSites];

    /// <summary>
    /// The name of the static field that holds the number of the first site of the body (the table is registered
    /// there); every report adds the index of its site to it.
    /// </summary>
    public string RaceFirstSiteName { get; init; } = GSharpInternalNames.RaceAccess.FirstSitePrefix + "unnamed";

    // The node of the operand that an operator macro passes by reference: the call that uses it reports the access
    private SyntaxNode? _referenceOperand;

    /// <summary>
    /// Rewrites <paramref name="node"/>, an operand that the caller passes by reference to the function that uses it
    /// (the target of an operator macro): the operand is the location itself, which the callee reports, so no report
    /// is made for it; the nodes inside it are reported as usual.
    /// </summary>
    /// <param name="node">The operand.</param>
    /// <returns>The rewritten operand.</returns>
    internal SyntaxNode? VisitAsReference(SyntaxNode node)
    {
        _referenceOperand = node;
        try
        {
            return Visit(node);
        }
        finally
        {
            _referenceOperand = null;
        }
    }

    // The report of the access that node is, which takes the next site number (so that the numbers follow the source
    // order, a node before the nodes inside it); null when the node is no access that is reported
    private RaceReport? PlanRaceReport(SyntaxNode? node)
    {
        if (node is not ExpressionSyntax expression)
        {
            return null;
        }

        if (node == _referenceOperand)
        {
            _referenceOperand = null;
            return null;
        }

        if (expression is InvocationExpressionSyntax invocation &&
            ManagedRaceAtomics.Plan(invocation, semanticModel) is { } atomic &&
            HasAtomicShape(invocation, atomic))
        {
            return new RaceReport(null, atomic, AddRaceSite(node, RaceSiteKind.Atomic));
        }

        if (expression is InvocationExpressionSyntax volatileCall &&
            ManagedRaceAtomics.PlanVolatile(volatileCall, semanticModel) is { } volatilePlan &&
            volatileCall.ArgumentList.Arguments is [{ NameColon: null } first, ..] &&
            !first.RefKindKeyword.IsKind(SyntaxKind.None))
        {
            return new RaceReport(null, null,
                AddRaceSite(node, volatilePlan.IsWrite ? RaceSiteKind.Write : RaceSiteKind.Read), volatilePlan);
        }

        return ManagedRaceAccess.PlanLocation(node, semanticModel) is { } location
            ? new RaceReport(location, null, AddRaceSite(node, location.SiteKind))
            : null;
    }

    // The arguments are those of the parameters, in order: the report stages the location in the first and reports in
    // the last, which C# evaluates in that order
    private static bool HasAtomicShape(InvocationExpressionSyntax invocation, RaceAtomicPlan plan)
    {
        var count = plan.Shape switch
        {
            RaceAtomicShape.NoOperand => 1,
            RaceAtomicShape.Value => 2,
            _ => 3
        };
        return invocation.ArgumentList.Arguments.Count == count &&
               invocation.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword) &&
               invocation.ArgumentList.Arguments[0].NameColon is null;
    }

    private int AddRaceSite(SyntaxNode node, RaceSiteKind kind)
    {
        var location = semanticModel.GetReportLocation(node);
        var span = location == Location.None ? default : location.GetLineSpan();
        var file = Path.GetFileName(span.Path);
        _raceSites.Add(string.IsNullOrEmpty(file)
            ? new RaceSiteEntry(SourcePlace.Unknown, 0, 0, kind)
            : new RaceSiteEntry(file, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, kind));
        return _raceSites.Count - 1;
    }

    // The visited node with its report: the call of the function that takes the location by reference and reports it,
    // which hands the location (or its value) back
    private SyntaxNode? WrapRaceReport(SyntaxNode node, SyntaxNode? visited, in RaceReport report)
    {
        if (visited is not ExpressionSyntax expression)
        {
            return visited;
        }

        if (report.Atomic is { } atomic && expression is InvocationExpressionSyntax call)
        {
            return WithOriginalTrivia(WrapAtomic(call, atomic, report.Site), node);
        }

        if (report.Volatile is { } volatilePlan && expression is InvocationExpressionSyntax volatileCall)
        {
            return WithOriginalTrivia(WrapVolatile(volatileCall, volatilePlan, report.Site), node);
        }

        if (report.Location is not { } location)
        {
            return visited;
        }

        if (location.OrderedStore)
        {
            // The assignment writes the element and the value together (WrapOrderedStore)
            var assignment = node.Parent;
            while (assignment is ParenthesizedExpressionSyntax)
            {
                assignment = assignment.Parent;
            }

            if (assignment is not null)
            {
                _orderedStores[assignment] = (report.Site, location.Type, location.IndexType);
            }

            return visited;
        }

        if (location.Use == RaceUse.Coalesce)
        {
            return WrapCoalesceTarget(node, expression, location, report.Site);
        }

        // <function>([in|ref] <location>, <site>)
        var (name, keyword) = location.Use switch
        {
            RaceUse.Read => (GSharpInternalNames.RaceAccess.Load, SyntaxKind.InKeyword),
            RaceUse.ReadVariable => (GSharpInternalNames.RaceAccess.ReadVariable, SyntaxKind.RefKeyword),
            RaceUse.Write when location.IsOutput => (GSharpInternalNames.RaceAccess.WriteOutput, SyntaxKind.OutKeyword),
            RaceUse.Write => (GSharpInternalNames.RaceAccess.WriteReference, SyntaxKind.RefKeyword),
            _ => (GSharpInternalNames.RaceAccess.UpdateReference, SyntaxKind.RefKeyword)
        };
        return WithOriginalTrivia(
            SyntaxFactory.InvocationExpression(
                ManagedNames.CreateMemberAccess(name),
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList([
                    SyntaxFactory.Argument(ParenthesizeConditional(expression.WithoutTrivia()))
                        .WithRefKindKeyword(SyntaxFactory.Token(keyword)),
                    SyntaxFactory.Argument(CreateSite(report.Site))
                ]))
            ),
            node);
    }

    // <target> ??= <value> reports the read when the target is evaluated and the write only when the value is assigned:
    // <coalesce target>(ref <target>, out var <stage>, <site>) ??= <coalesce value><<type>>(<stage>, <value>, <site>)
    private SyntaxNode WrapCoalesceTarget(SyntaxNode node, ExpressionSyntax target, RaceLocationPlan location, int site)
    {
        var assignment = node.Parent;
        while (assignment is ParenthesizedExpressionSyntax)
        {
            assignment = assignment.Parent;
        }

        var stage = GSharpInternalNames.RaceAccess.StagePrefix + site.ToString(CultureInfo.InvariantCulture);
        if (assignment is not null)
        {
            _coalesceAssignments[assignment] = (site, location.Type, stage);
        }

        return WithOriginalTrivia(
            CallRace(
                GSharpInternalNames.RaceAccess.CoalesceTarget,
                ByReference(ParenthesizeConditional(target.WithoutTrivia())),
                DeclareOut(stage),
                SyntaxFactory.Argument(CreateSite(site))),
            node);
    }

    // The value of a ??= whose target is staged (WrapCoalesceTarget), which reports the write when it is evaluated
    private SyntaxNode? WrapCoalesceValue(AssignmentExpressionSyntax original, SyntaxNode? visited)
    {
        if (!_coalesceAssignments.TryGetValue(original, out var staged) ||
            visited is not AssignmentExpressionSyntax rewritten)
        {
            return visited;
        }

        _coalesceAssignments.Remove(original);

        var value = CallRace(
            CreateGenericName(GSharpInternalNames.RaceAccess.CoalesceValue, staged.Type.ToCsharpTypeSyntax()),
            SyntaxFactory.Argument(SyntaxFactory.IdentifierName(staged.Stage)),
            SyntaxFactory.Argument(rewritten.Right.WithoutTrivia()),
            SyntaxFactory.Argument(CreateSite(staged.Site)));
        return rewritten.WithRight(value.WithTriviaFrom(rewritten.Right));
    }

    // A ref conditional is written in parentheses where it follows ref, in or out: ref (c ? ref a[i] : ref b[i])
    private static ExpressionSyntax ParenthesizeConditional(ExpressionSyntax expression) =>
        expression is ConditionalExpressionSyntax ? SyntaxFactory.ParenthesizedExpression(expression) : expression;

    // The simple assignment <array>[<index>] = <value> whose value writes memory, written so that C# checks the element
    // after the value: <store><<element type>>(<array>, <index>, <value>, <site>)
    private SyntaxNode? WrapOrderedStore(AssignmentExpressionSyntax original, SyntaxNode? visited)
    {
        if (!_orderedStores.TryGetValue(original, out var store) ||
            visited is not AssignmentExpressionSyntax
            {
                Left: var left,
                Right: var value
            } ||
            left.UnwrapParentheses() is not ElementAccessExpressionSyntax
            {
                ArgumentList.Arguments: [{ Expression: var index }]
            } element)
        {
            return visited;
        }

        _orderedStores.Remove(original);

        // The element type is spelled: the value converts to it, as the assignment converts it
        var name = SyntaxFactory.GenericName(
            SyntaxFactory.Identifier(GSharpInternalNames.RaceAccess.Store),
            SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(store.Type.ToCsharpTypeSyntax()))
        );
        return WithOriginalTrivia(
            SyntaxFactory.InvocationExpression(
                ManagedNames.CreateMemberAccess(name),
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList([
                    SyntaxFactory.Argument(element.Expression.WithoutTrivia()),
                    SyntaxFactory.Argument(ConvertWideIndex(index.WithoutTrivia(), store.IndexType)),
                    SyntaxFactory.Argument(value.WithoutTrivia()),
                    SyntaxFactory.Argument(CreateSite(store.Site))
                ]))
            ),
            original);
    }

    // The wrapper takes the trivia of the node it stands for, without the conditional compilation directives that the
    // rewriter leaves out of the copy (VisitTrivia), so that the line breaks and the spaces around the access stay
    private static TExpression WithOriginalTrivia<TExpression>(TExpression wrapper, SyntaxNode node)
        where TExpression : SyntaxNode
    {
        var leading = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        foreach (var trivia in node.GetLeadingTrivia())
        {
            if (!IsConditionalCompilationTrivia(trivia))
            {
                leading.Add(trivia);
            }
        }

        var trailing = ImmutableArray.CreateBuilder<SyntaxTrivia>();
        foreach (var trivia in node.GetTrailingTrivia())
        {
            if (!IsConditionalCompilationTrivia(trivia))
            {
                trailing.Add(trivia);
            }
        }

        return wrapper.WithLeadingTrivia(leading).WithTrailingTrivia(trailing);
    }

    // An index that C# converts to ulong or nuint is checked as it is evaluated, before the value (conv.ovf.i.un), and
    // the store checks the bounds after it: the conversion is the argument, checked((long)<index>) or
    // checked((nint)<index>), so that it overflows where C# does and the store takes the index as a long
    private static ExpressionSyntax ConvertWideIndex(ExpressionSyntax index, SpecialType indexType)
    {
        TypeSyntax? target = indexType switch
        {
            SpecialType.System_UInt64 => SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.LongKeyword)),
            SpecialType.System_UIntPtr => SyntaxFactory.IdentifierName("nint"),
            _ => null
        };
        return target is null
            ? index
            : SyntaxFactory.CheckedExpression(
                SyntaxKind.CheckedExpression,
                SyntaxFactory.CastExpression(target, SyntaxFactory.ParenthesizedExpression(index)));
    }

    // Volatile.Read(ref <location>) and Volatile.Write(ref <location>, <value>) report the location as a read and a
    // write: the first argument is the reference that the report hands back
    //   Volatile.Read(in <read>(in <location>, <site>))   Volatile.Write(ref <write>(ref <location>, <site>), <value>)
    private InvocationExpressionSyntax WrapVolatile(InvocationExpressionSyntax call, RaceVolatilePlan plan, int site)
    {
        var arguments = call.ArgumentList.Arguments;
        var location = arguments[0].Expression.WithoutTrivia();
        var reported = plan.IsWrite
            ? CallRace(GSharpInternalNames.RaceAccess.WriteReference, ByReference(location),
                SyntaxFactory.Argument(CreateSite(site)))
            : CallRace(GSharpInternalNames.RaceAccess.ReadReference,
                SyntaxFactory.Argument(location).WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword)),
                SyntaxFactory.Argument(CreateSite(site)));
        var wrapped = arguments[0].WithExpression(reported);
        if (!plan.IsWrite)
        {
            wrapped = wrapped.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword));
        }

        return call.WithArgumentList(call.ArgumentList.WithArguments(arguments.Replace(arguments[0], wrapped)));
    }

    // The atomic call with its arguments wrapped so that the report is made after they are evaluated, in the order C#
    // evaluates them (the location first, then each operand): the location is staged in the first argument, the
    // operands are kept or reported in the next ones
    private InvocationExpressionSyntax WrapAtomic(InvocationExpressionSyntax call, RaceAtomicPlan plan, int site)
    {
        var arguments = call.ArgumentList.Arguments;
        var location = arguments[0].Expression.WithoutTrivia();
        var type = plan.OperandType.ToCsharpTypeSyntax();
        var family = NumberLiteral((int)plan.Family);
        var usesResult = SyntaxFactory.LiteralExpression(
            plan.UsesResult ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression);
        var siteNumber = CreateSite(site);
        var counter = site.ToString(CultureInfo.InvariantCulture);
        var stage = GSharpInternalNames.RaceAccess.StagePrefix + counter;
        var first = GSharpInternalNames.RaceAccess.FirstPrefix + counter;

        if (plan.Shape == RaceAtomicShape.NoOperand)
        {
            // <call>(ref <atomic reference>(ref <location>, <family>, <operand>, <uses result>, <site>))
            var reported = CallRace(
                GSharpInternalNames.RaceAccess.AtomicReference,
                WithNegate(plan.NegateOperand,
                ByReference(location),
                SyntaxFactory.Argument(family),
                SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(
                    SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(plan.FixedOperand))),
                SyntaxFactory.Argument(usesResult),
                SyntaxFactory.Argument(siteNumber)));
            return call.WithArgumentList(call.ArgumentList.WithArguments(
                arguments.Replace(arguments[0], arguments[0].WithExpression(reported))));
        }

        // ref <stage>(ref <location>, out var <stage local>)
        var staged = CallRace(
            GSharpInternalNames.RaceAccess.AtomicStage,
            ByReference(location),
            DeclareOut(stage));
        var wrappedLocation = arguments[0].WithExpression(staged);
        if (plan.Shape == RaceAtomicShape.Value)
        {
            // <value><<type>>(<stage local>, <operand>, <family>, <uses result>, <site>)
            var operand = CallRace(
                CreateGenericName(GSharpInternalNames.RaceAccess.AtomicValue, type),
                WithNegate(plan.NegateOperand,
                SyntaxFactory.Argument(SyntaxFactory.IdentifierName(stage)),
                SyntaxFactory.Argument(arguments[1].Expression.WithoutTrivia()),
                SyntaxFactory.Argument(family),
                SyntaxFactory.Argument(usesResult),
                SyntaxFactory.Argument(siteNumber)));
            return call.WithArgumentList(call.ArgumentList.WithArguments(SyntaxFactory.SeparatedList([
                wrappedLocation,
                arguments[1].WithExpression(operand)
            ])));
        }

        // The first operand is kept for the report of the second:
        // <first><<type>>(<operand>, out var <first local>), then
        // <compare><<type>>(<stage local>, <first local>, <operand>, <first is expected>, <uses result>, <site>)
        var kept = CallRace(
            CreateGenericName(GSharpInternalNames.RaceAccess.AtomicFirst, type),
            SyntaxFactory.Argument(arguments[1].Expression.WithoutTrivia()),
            DeclareOut(first));
        var compare = CallRace(
            CreateGenericName(GSharpInternalNames.RaceAccess.AtomicCompare, type),
            SyntaxFactory.Argument(SyntaxFactory.IdentifierName(stage)),
            SyntaxFactory.Argument(SyntaxFactory.IdentifierName(first)),
            SyntaxFactory.Argument(arguments[2].Expression.WithoutTrivia()),
            SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(
                plan.FirstIsExpected ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression)),
            SyntaxFactory.Argument(usesResult),
            SyntaxFactory.Argument(siteNumber));
        return call.WithArgumentList(call.ArgumentList.WithArguments(SyntaxFactory.SeparatedList([
            wrappedLocation,
            arguments[1].WithExpression(kept),
            arguments[2].WithExpression(compare)
        ])));
    }

    // The arguments, and the negate flag of the report of a subtraction or a decrement after them
    private static ArgumentSyntax[] WithNegate(bool negate, params ArgumentSyntax[] arguments) =>
        negate
            ? [.. arguments, SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression))]
            : arguments;

    // <first site> + <index>, or the first site for the first one
    private ExpressionSyntax CreateSite(int index) =>
        index == 0
            ? SyntaxFactory.IdentifierName(RaceFirstSiteName)
            : SyntaxFactory.BinaryExpression(
                SyntaxKind.AddExpression,
                SyntaxFactory.IdentifierName(RaceFirstSiteName),
                NumberLiteral(index));

    private static LiteralExpressionSyntax NumberLiteral(int value) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(value));

    // out var <name>
    private static ArgumentSyntax DeclareOut(string name) =>
        SyntaxFactory.Argument(
            SyntaxFactory.DeclarationExpression(
                SyntaxFactory.IdentifierName("var"),
                SyntaxFactory.SingleVariableDesignation(SyntaxFactory.Identifier(name))
            )
        ).WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.OutKeyword));

    private static GenericNameSyntax CreateGenericName(string name, TypeSyntax type) =>
        SyntaxFactory.GenericName(
            SyntaxFactory.Identifier(name),
            SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(type)));

    // global::Kassyi.GSharp.Core.ManagedGpuContext.<member>(<arguments>)
    private static InvocationExpressionSyntax CallRace(string member, params ArgumentSyntax[] arguments) =>
        SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(member),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments)));

    private static InvocationExpressionSyntax CallRace(SimpleNameSyntax member,
        params ArgumentSyntax[] arguments) =>
        SyntaxFactory.InvocationExpression(
            ManagedNames.CreateMemberAccess(member),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments)));
}
