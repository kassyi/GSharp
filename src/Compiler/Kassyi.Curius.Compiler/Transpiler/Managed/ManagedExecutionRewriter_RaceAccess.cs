using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// One access site of a managed body: the place in the user's source of an access that the body reports to a race
/// entry, and what it does. The sites of a body are written as the table that the numbers of its reports index.
/// </summary>
/// <param name="File">The source file name, without its directory.</param>
/// <param name="Line">The 1-based line.</param>
/// <param name="Column">The 1-based column.</param>
/// <param name="Kind">What the access does.</param>
/// <param name="Check">Whether the race detector checks the site.</param>
internal readonly record struct RaceSiteEntry(
    string File,
    int Line,
    int Column,
    RaceSiteKind Kind,
    RaceSiteCheck Check = RaceSiteCheck.Checked);

internal sealed partial class ManagedExecutionRewriter
{
    // What the report of one node is: its plan and its site number
    private readonly record struct RaceReport(
        RaceLocationPlan? Location,
        RaceAtomicPlan? Atomic,
        int Site,
        RaceVolatilePlan? Volatile = null,
        AtomicRole[]? Roles = null,
        int Argument = 0);

    // Made by the first site: a body without a raced access has none
    private ImmutableArray<RaceSiteEntry>.Builder? _raceSites;

    // The simple assignments of a stack form whose value may wait for the other threads, and whose target is reported
    // after the value (<assign>): the site number and the type of the target, by assignment
    private readonly Dictionary<SyntaxNode, (int Site, ITypeSymbol Type)> _assignments = [];

    // The ??= assignments whose target reports its read when it is evaluated and its write when the value is assigned:
    // the site number, the type of the target and the local that holds the address, by assignment
    private readonly Dictionary<SyntaxNode, (int Site, ITypeSymbol Type, string Stage)> _coalesceAssignments = [];

    // The simple assignments whose element is stored together with its value (RaceLocationPlan.OrderedStore): the site
    // number and the type of the element, by assignment
    private readonly Dictionary<SyntaxNode, (int Site, ITypeSymbol Type, SpecialType IndexType)> _orderedStores = [];

    /// <summary>The access sites of the body, in the order the rewriter met them: the table its reports index.</summary>
    /// <exception cref="InvalidOperationException">
    /// A report that waits for its assignment (<see cref="WrapAssign"/>) was never written: the write it stands for
    /// would be left out of the body without a diagnostic. The ordered stores and the coalesce stages are not checked:
    /// a leftover of those was silent before the assignment form existed, and the body is generated all the same.
    /// </exception>
    public ImmutableArray<RaceSiteEntry> RaceSites
    {
        get
        {
            if (_assignments.Count > 0)
            {
                throw new InvalidOperationException(
                    $"{_assignments.Count} race reports were registered for an assignment that the rewriter did not " +
                    "wrap, so the body would not report them.");
            }

            return _raceSites?.ToImmutable() ?? [];
        }
    }

    /// <summary>
    /// The name of the static field that holds the number of the first site of the body (the table is registered
    /// there); every report adds the index of its site to it.
    /// </summary>
    public string RaceFirstSiteName { get; init; } = CuriusInternalNames.RaceAccess.FirstSitePrefix + "unnamed";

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
            GetAtomicRoles(invocation, atomic) is { } roles)
        {
            return new RaceReport(null, atomic, AddRaceSite(node, RaceSiteKind.Atomic), Roles: roles);
        }

        // The location is the argument that binds to the first parameter, whichever way it is written
        if (expression is InvocationExpressionSyntax volatileCall &&
            ManagedRaceAtomics.PlanVolatile(volatileCall, semanticModel) is { } volatilePlan &&
            semanticModel.GetSymbol(volatileCall) is IMethodSymbol volatileMethod &&
            ManagedRaceAtomics.GetLocationArgument(volatileCall, volatileMethod) is { } locationArgument)
        {
            return new RaceReport(null, null,
                AddRaceSite(node, volatilePlan.IsWrite ? RaceSiteKind.Write : RaceSiteKind.Read, RaceSiteCheck.Volatile),
                volatilePlan,
                Argument: locationArgument);
        }

        return ManagedRaceAccess.PlanLocation(node, semanticModel) is { } location
            ? new RaceReport(location, null, AddRaceSite(node, location.SiteKind, GetSiteCheck(node, location)))
            : null;
    }

    // The check of the site: the plan's, or not checked for a write that is reported before a value that may wait for the
    // other threads. [WHY] Only a simple assignment of a stack form reports its write after the value (<assign>, or the
    // store of an element); a compound assignment, ++ and --, a deconstruction and an assignment through an out
    // parameter report before it, in an epoch that the wait may end, which would turn an access that the barrier orders
    // into a race. The state machine puts a call that waits into a temporary before the statement, so it is not affected
    private RaceSiteCheck GetSiteCheck(SyntaxNode node, RaceLocationPlan location) =>
        location.Check == RaceSiteCheck.Checked && ReportsBeforeAWaitingValue(node, location)
            ? RaceSiteCheck.WaitingValue
            : location.Check;

    private bool ReportsBeforeAWaitingValue(SyntaxNode node, RaceLocationPlan location)
    {
        if (bodyKind != ManagedBodyKind.StackBody || location.OrderedStore ||
            location.Use is not (RaceUse.Write or RaceUse.Update))
        {
            return false;
        }

        if (location.Use == RaceUse.Write && !location.IsOutput && FindWaitingAssignment(node) is not null)
        {
            return false;
        }

        // The target of the assignment, through parentheses, a! and the tuple of a deconstruction
        var current = node;
        while (current.Parent is ParenthesizedExpressionSyntax or TupleExpressionSyntax or ArgumentSyntax
               {
                   Parent: TupleExpressionSyntax
               } or PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
        {
            current = current.Parent;
        }

        return current.Parent switch
        {
            AssignmentExpressionSyntax assignment when assignment.Left == current =>
                ValueMayWait(assignment.Right) || (semanticModel.GetSymbol(assignment) is IMethodSymbol compound &&
                ManagedRaceAccess.MayWaitOnStack(compound, semanticModel.Compilation)),
            PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax => semanticModel.GetSymbol(current.Parent) is
                IMethodSymbol step && ManagedRaceAccess.MayWaitOnStack(step, semanticModel.Compilation),
            _ => false
        };
    }

    private bool ValueMayWait(ExpressionSyntax value) =>
        ManagedRaceAccess.MayWaitOnStack(value, semanticModel) || ManagedRaceAccess.MayWaitImplicitly(value, semanticModel);

    // The role of each argument of the atomic call, in the order the arguments are written (and so evaluated): the location
    // and the operands are told by the parameter each binds to, as named arguments may reorder them; null when the call is
    // not written in a form the wrappers handle (a parameter bound twice or not at all, a location passed by value)
    private enum AtomicRole
    {
        Location,
        FirstParameter,
        SecondParameter
    }

    private AtomicRole[]? GetAtomicRoles(InvocationExpressionSyntax invocation, RaceAtomicPlan plan)
    {
        var count = plan.Shape switch
        {
            RaceAtomicShape.NoOperand => 1,
            RaceAtomicShape.Value => 2,
            _ => 3
        };
        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count != count || semanticModel.GetSymbol(invocation) is not IMethodSymbol method)
        {
            return null;
        }

        var roles = new AtomicRole[count];
        var seen = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var index = arguments[i].NameColon is { } name ? ManagedRaceAtomics.IndexOfParameter(method, name.Name.Identifier.ValueText) : i;
            if (index < 0 || index >= count || seen[index])
            {
                return null;
            }

            seen[index] = true;
            roles[i] = (AtomicRole)index;
            if (roles[i] == AtomicRole.Location && arguments[i].RefKindKeyword.Kind() is not
                (SyntaxKind.RefKeyword or SyntaxKind.InKeyword))
            {
                return null;
            }
        }

        return roles;
    }

    private int AddRaceSite(SyntaxNode node, RaceSiteKind kind, RaceSiteCheck check = RaceSiteCheck.Checked)
    {
        var location = semanticModel.GetReportLocation(node);
        var span = location == Location.None ? default : location.GetLineSpan();
        var file = Path.GetFileName(span.Path);
        _raceSites ??= ImmutableArray.CreateBuilder<RaceSiteEntry>();
        _raceSites.Add(string.IsNullOrEmpty(file)
            ? new RaceSiteEntry(SourcePlace.Unknown, 0, 0, kind, check)
            : new RaceSiteEntry(file, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, kind, check));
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
            return WithOriginalTrivia(WrapAtomic(call, atomic, report.Site, report.Roles ?? []), node);
        }

        if (report.Volatile is { } volatilePlan && expression is InvocationExpressionSyntax volatileCall)
        {
            return WithOriginalTrivia(WrapVolatile(volatileCall, volatilePlan, report.Site, report.Argument), node);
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

        if (location.Use == RaceUse.Write && !location.IsOutput && FindWaitingAssignment(node) is { } waiting)
        {
            // The assignment writes the target and the value together (WrapAssign)
            _assignments[waiting] = (report.Site, location.Type);
            return visited;
        }

        // <function>([in|ref] <location>, <site>)
        var (name, keyword) = location.Use switch
        {
            RaceUse.Read => (CuriusInternalNames.RaceAccess.Load, SyntaxKind.InKeyword),
            RaceUse.ReadReference => (CuriusInternalNames.RaceAccess.ReadReference, SyntaxKind.InKeyword),
            RaceUse.Write when location.IsOutput => (CuriusInternalNames.RaceAccess.WriteOutput, SyntaxKind.OutKeyword),
            RaceUse.Write => (CuriusInternalNames.RaceAccess.WriteReference, SyntaxKind.RefKeyword),
            _ => (CuriusInternalNames.RaceAccess.UpdateReference, SyntaxKind.RefKeyword)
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

    // The simple assignment <target> = <value> that node is the target of, in a stack form, when the value may wait for the
    // other threads: the write is made after the wait, so it is reported there (an element of an array is stored with its
    // value already, WrapOrderedStore); null for any other node
    private AssignmentExpressionSyntax? FindWaitingAssignment(SyntaxNode node)
    {
        // An element of an array is checked after the value in C#, which the reference taken first would not do
        if (bodyKind != ManagedBodyKind.StackBody ||
            semanticModel.GetSafeOperation(node) is IArrayElementReferenceOperation)
        {
            return null;
        }

        var current = node;
        while (current.Parent is ParenthesizedExpressionSyntax)
        {
            current = current.Parent;
        }

        return current.Parent is AssignmentExpressionSyntax
        {
            RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
            Right: not RefExpressionSyntax
        } assignment &&
               assignment.Left == current &&
               ManagedRaceAccess.MayWaitOnStack(assignment.Right, semanticModel)
            ? assignment
            : null;
    }

    // <target> = <value> whose value may wait, written so that the write is reported after it:
    // <assign>(ref <target>, <value>, <site>). The target is evaluated first, as C# does; the type of the call is that of
    // the target, which the value converts to
    private SyntaxNode? WrapAssign(AssignmentExpressionSyntax original, SyntaxNode? visited)
    {
        if (!_assignments.TryGetValue(original, out var staged) ||
            visited is not AssignmentExpressionSyntax { Left: var left, Right: var value })
        {
            return visited;
        }

        _assignments.Remove(original);

        // [WHY] The target type is written: the reference to the target is an exact bound of T, so a value that converts
        // to it only as a constant (a switch expression of 1 and 2 into a byte, which has the natural type int) would give
        // no candidate and CS0411. A type that is or contains an anonymous type (an array of them, a tuple holding one)
        // cannot be written, and the value has exactly that type
        SimpleNameSyntax member = ManagedRaceAccess.ContainsAnonymousType(staged.Type)
            ? SyntaxFactory.IdentifierName(CuriusInternalNames.RaceAccess.Assign)
            : SyntaxFactory.GenericName(
                SyntaxFactory.Identifier(CuriusInternalNames.RaceAccess.Assign),
                SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList(staged.Type.ToCsharpTypeSyntax())));
        return WithOriginalTrivia(
            CallRace(member,
                ByReference(ParenthesizeConditional(left.WithoutTrivia())),
                SyntaxFactory.Argument(value.WithoutTrivia()),
                SyntaxFactory.Argument(CreateSite(staged.Site))),
            original);
    }

    // <target> ??= <value> reports the read when the target is evaluated and the write only when the value is assigned:
    // <coalesce target>(ref <target>, out var <stage>, <site>) ??= <coalesce value><<type>>(<stage>, <value>, <site>)
    private SyntaxNode WrapCoalesceTarget(SyntaxNode node, ExpressionSyntax target, RaceLocationPlan location, int site)
    {
        // The target is the element itself (a[i] ??= v), or the receiver of the property that is assigned (a[i].P ??= v)
        var assignment = node.Parent;
        while (assignment is ParenthesizedExpressionSyntax or MemberAccessExpressionSyntax)
        {
            assignment = assignment.Parent;
        }

        var stage = CuriusInternalNames.RaceAccess.StagePrefix + site.ToString(CultureInfo.InvariantCulture);
        if (assignment is not null)
        {
            _coalesceAssignments[assignment] = (site, location.Type, stage);
        }

        return WithOriginalTrivia(
            CallRace(
                CuriusInternalNames.RaceAccess.CoalesceTarget,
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

        // The value has the type of the ??= expression, which is the type that the right side converts to (byte for a ??= 7 on a
        // byte? element, where the constant converts; object for an anonymous type that cannot be named); the location gives
        // the size of the write
        var valueType = semanticModel.GetSafeOperation(original)?.Type ?? semanticModel.GetTypeSymbol(original.Right) ??
                        staged.Type;
        var value = CallRace(
            SyntaxFactory.GenericName(
                SyntaxFactory.Identifier(CuriusInternalNames.RaceAccess.CoalesceValue),
                SyntaxFactory.TypeArgumentList(SyntaxFactory.SeparatedList([
                    staged.Type.ToCsharpTypeSyntax(),
                    valueType.ToCsharpTypeSyntax()
                ]))),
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
            SyntaxFactory.Identifier(CuriusInternalNames.RaceAccess.Store),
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
    // the store checks the bounds after it: the conversion is a call that checks it where C# does, <wide index>(<index>),
    // outside of which the index is evaluated in the context of the user's code, and the store takes a long
    private static ExpressionSyntax ConvertWideIndex(ExpressionSyntax index, SpecialType indexType)
    {
        return indexType is SpecialType.System_UInt64 or SpecialType.System_UIntPtr
            ? CallRace(CuriusInternalNames.RaceAccess.WideIndex, SyntaxFactory.Argument(index))
            : index;
    }

    // Volatile.Read(ref <location>) and Volatile.Write(ref <location>, <value>) report the location as a read and a
    // write: the first argument is the reference that the report hands back
    //   Volatile.Read(in <read>(in <location>, <site>))   Volatile.Write(ref <write>(ref <location>, <site>), <value>)
    private InvocationExpressionSyntax WrapVolatile(InvocationExpressionSyntax call, RaceVolatilePlan plan, int site,
        int argument)
    {
        var arguments = call.ArgumentList.Arguments;
        var location = arguments[argument].Expression.WithoutTrivia();
        var reported = plan.IsWrite
            ? CallRace(CuriusInternalNames.RaceAccess.WriteReference, ByReference(location),
                SyntaxFactory.Argument(CreateSite(site)))
            : CallRace(CuriusInternalNames.RaceAccess.ReadReference,
                SyntaxFactory.Argument(location).WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword)),
                SyntaxFactory.Argument(CreateSite(site)));
        var wrapped = arguments[argument].WithExpression(reported);
        if (!plan.IsWrite)
        {
            wrapped = wrapped.WithRefKindKeyword(SyntaxFactory.Token(SyntaxKind.InKeyword));
        }

        return call.WithArgumentList(call.ArgumentList.WithArguments(
            arguments.Replace(arguments[argument], wrapped)));
    }

    // The atomic call with its arguments wrapped so that the report is made once all of them are evaluated, in the order they
    // are written (C# evaluates them so, whichever parameter each binds to): every argument but the last one keeps what it
    // evaluated (the location is staged as an address, an operand is kept in a local), and the last one reports
    //   <call>(ref <stage>(ref <location>, out var <s>), <value>(<s>, <operand>, ...))      the location first
    //   <call>(<keep>(<operand>, out var <k>), ref <at>(ref <location>, <k>, ...))            the location last
    private InvocationExpressionSyntax WrapAtomic(InvocationExpressionSyntax call, RaceAtomicPlan plan, int site,
        AtomicRole[] roles)
    {
        var arguments = call.ArgumentList.Arguments;
        var family = NumberLiteral((int)plan.Family);
        var usesResult = SyntaxFactory.LiteralExpression(
            plan.UsesResult ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression);
        var siteNumber = CreateSite(site);

        if (plan.Shape == RaceAtomicShape.NoOperand)
        {
            // <call>(ref <atomic reference>(ref <location>, <family>, <operand>, <uses result>, <site>))
            var location = arguments[0].Expression.WithoutTrivia();
            var reported = CallRace(
                arguments[0].RefKindKeyword.IsKind(SyntaxKind.InKeyword)
                    ? CuriusInternalNames.RaceAccess.AtomicRead
                    : CuriusInternalNames.RaceAccess.AtomicReference,
                WithNegate(plan.NegateOperand,
                SyntaxFactory.Argument(location).WithRefKindKeyword(arguments[0].RefKindKeyword),
                SyntaxFactory.Argument(family),
                SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(
                    SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(plan.FixedOperand))),
                SyntaxFactory.Argument(usesResult),
                SyntaxFactory.Argument(siteNumber)));
            return call.WithArgumentList(call.ArgumentList.WithArguments(
                arguments.Replace(arguments[0], arguments[0].WithExpression(reported))));
        }

        var type = plan.OperandType.ToCsharpTypeSyntax();
        var counter = site.ToString(CultureInfo.InvariantCulture);
        var stage = CuriusInternalNames.RaceAccess.StagePrefix + counter;
        var kept = new[]
        {
            CuriusInternalNames.RaceAccess.FirstPrefix + counter,
            CuriusInternalNames.RaceAccess.FirstPrefix + counter + "b"
        };
        var last = roles.Length - 1;
        // The compared operand is the second parameter of Interlocked.CompareExchange(location, value, comparand) and the
        // first of Gpu.AtomicCAS(address, compare, value): the one evaluated first is expected when it is that one
        var comparand = plan.FirstIsExpected ? AtomicRole.FirstParameter : AtomicRole.SecondParameter;
        var firstEvaluated = roles[0] == AtomicRole.Location ? roles[1] : roles[0];
        var firstIsExpected = SyntaxFactory.LiteralExpression(
            firstEvaluated == comparand ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression);

        var wrapped = new ArgumentSyntax[arguments.Count];
        var operandsSeen = 0;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var expression = argument.Expression.WithoutTrivia();
            ExpressionSyntax replacement;
            if (roles[i] == AtomicRole.Location)
            {
                if (i != last)
                {
                    // ref <stage>(ref <location>, out var <stage local>)
                    replacement = CallRace(CuriusInternalNames.RaceAccess.AtomicStage, ByReference(expression),
                        DeclareOut(stage));
                }
                else if (plan.Shape == RaceAtomicShape.Value)
                {
                    // <at><<type>>(ref <location>, <kept operand>, <family>, <uses result>, <site>)
                    replacement = CallRace(
                        CreateGenericName(CuriusInternalNames.RaceAccess.AtomicAt, type),
                        WithNegate(plan.NegateOperand,
                        ByReference(expression),
                        SyntaxFactory.Argument(SyntaxFactory.IdentifierName(kept[0])),
                        SyntaxFactory.Argument(family),
                        SyntaxFactory.Argument(usesResult),
                        SyntaxFactory.Argument(siteNumber)));
                }
                else
                {
                    replacement = CallRace(
                        CreateGenericName(CuriusInternalNames.RaceAccess.AtomicAtCompare, type),
                        ByReference(expression),
                        SyntaxFactory.Argument(SyntaxFactory.IdentifierName(kept[0])),
                        SyntaxFactory.Argument(SyntaxFactory.IdentifierName(kept[1])),
                        SyntaxFactory.Argument(firstIsExpected),
                        SyntaxFactory.Argument(usesResult),
                        SyntaxFactory.Argument(siteNumber));
                }
            }
            else if (i != last)
            {
                // <keep><<type>>(<operand>, out var <kept local>)
                replacement = CallRace(
                    CreateGenericName(CuriusInternalNames.RaceAccess.AtomicFirst, type),
                    SyntaxFactory.Argument(expression),
                    DeclareOut(kept[operandsSeen]));
                operandsSeen++;
            }
            else if (plan.Shape == RaceAtomicShape.Value)
            {
                // <value><<type>>(<stage local>, <operand>, <family>, <uses result>, <site>)
                replacement = CallRace(
                    CreateGenericName(CuriusInternalNames.RaceAccess.AtomicValue, type),
                    WithNegate(plan.NegateOperand,
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(stage)),
                    SyntaxFactory.Argument(expression),
                    SyntaxFactory.Argument(family),
                    SyntaxFactory.Argument(usesResult),
                    SyntaxFactory.Argument(siteNumber)));
            }
            else
            {
                // <compare><<type>>(<stage local>, <first operand>, <operand>, <first is expected>, <uses result>, <site>)
                replacement = CallRace(
                    CreateGenericName(CuriusInternalNames.RaceAccess.AtomicCompare, type),
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(stage)),
                    SyntaxFactory.Argument(SyntaxFactory.IdentifierName(kept[0])),
                    SyntaxFactory.Argument(expression),
                    SyntaxFactory.Argument(firstIsExpected),
                    SyntaxFactory.Argument(usesResult),
                    SyntaxFactory.Argument(siteNumber));
            }

            wrapped[i] = argument.WithExpression(replacement);
        }

        return call.WithArgumentList(call.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(wrapped)));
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

    // global::Kassyi.Curius.Core.ManagedGpuContext.<member>(<arguments>)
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
