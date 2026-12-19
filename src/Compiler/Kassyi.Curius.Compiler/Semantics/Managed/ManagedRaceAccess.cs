using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Which expressions of a managed body access memory that other GPU threads can see, and how: the plan that decides what
/// the managed path reports to the race entries before it makes the access (<c>ManagedGpuContext.__curius_race_read</c>,
/// <c>__curius_race_write</c> and <c>__curius_race_atomic</c>), with no text written.
/// </summary>
/// <remarks>
/// <para>
/// A <em>location</em> is an array element, a <c>Span&lt;T&gt;</c>, <c>ReadOnlySpan&lt;T&gt;</c> or
/// <c>SharedMemory&lt;T&gt;</c> element (a ref-returning indexer), a pointer indirection (<c>*p</c>, <c>p[i]</c>,
/// <c>p-&gt;f</c>), a <c>ref</c> local, a <c>ref</c>, <c>in</c> or <c>out</c> parameter, the result of a ref-returning
/// call, <c>this</c> of a struct, or a field of one of these that is a value (<c>a[i].f.g</c>). What kind of location a
/// node is comes from its operation; how the code uses it comes from the node it sits in
/// (<see cref="GetUse"/>), so that a lowered tree, whose operations map back to the original, is judged by what it does
/// and not by where the user wrote it. The local variables and by-value parameters of a thread are not locations: only
/// that thread sees them.
/// </para>
/// <para>
/// A use that makes no access of its own is not reported: a <c>ref</c>, <c>out</c> or <c>in</c> argument and a
/// <c>ref</c> expression only name the location (the callee that uses it reports it), a receiver of a field or a method
/// of a value type is part of the chain that the outermost field access reports, and <c>&amp;</c> takes an address.
/// </para>
/// <para>
/// Not reported, and so not seen by the detector: a read of the elements of a <c>foreach</c>, the elements that a call
/// outside the compilation reads or writes through a span, array or reference it receives (<c>Span.Fill</c>,
/// <c>Array.Copy</c>), a null-conditional element access (<c>a?[i]</c>), an element of a pointer type and a location of
/// a <c>ref struct</c> type (the header of a span, which holds no data that another thread reads).
/// </para>
/// </remarks>
internal static class ManagedRaceAccess
{
    /// <summary>
    /// The plan of the location <paramref name="node"/>; <see langword="null"/> when it is not a location, or its use
    /// makes no access.
    /// </summary>
    public static RaceLocationPlan? PlanLocation(SyntaxNode node, SemanticModel model)
    {
        if (node is not ExpressionSyntax expression || !IsCandidate(expression) || IsUnevaluated(expression))
        {
            return null;
        }

        var use = GetUse(expression, model);
        // a! as the target of an assignment is the location; a! that is read leaves the read to what it suppresses
        if (use == RaceUse.None || use == RaceUse.Read && IsNullForgiving(expression) ||
            GetLocationType(expression, model) is not { } type ||
            type is IPointerTypeSymbol or IFunctionPointerTypeSymbol or { IsRefLikeType: true })
        {
            return null;
        }

        var indexType = use == RaceUse.Write ? GetOrderedStoreIndexType(expression, model) : SpecialType.None;
        return new RaceLocationPlan(use, type, indexType != SpecialType.None,
            IsOutput: use == RaceUse.Write && IsRootedInOutParameter(expression, model),
            IndexType: indexType,
            Check: GetSiteCheck(expression, model));
    }

    // A volatile field is not a plain access on the GPU; the receiver of a property of a struct is reported as a whole,
    // which says more than the accessor does. The detector does not check either site (it may miss a race there, and never
    // reports one that is not)
    // [WHY] Only a property is marked. The indexer and the methods of a struct that is device code report the fields they
    // touch themselves (the use of the element names the location only), so no whole-receiver report exists to mark. Not
    // marked, because the whole read is the exact access: Nullable<T> (its fields are private, so safe C# writes only the
    // whole element, and a whole-element read cannot be a false report), and an extension property whose receiver is
    // taken by value (the receiver is a copy). A property of other code outside the compilation (Matrix3x2.Translation,
    // whose fields are written one by one) is marked
    private static RaceSiteCheck GetSiteCheck(ExpressionSyntax expression, SemanticModel model)
    {
        if (model.GetSymbol(expression) is IFieldSymbol { IsVolatile: true })
        {
            return RaceSiteCheck.Volatile;
        }

        // The receiver may be parenthesized or followed by !: both still name the element itself (a variable), on which the
        // getter runs. A cast and a null-conditional access make a value (a copy that the getter reads), which the reported
        // whole read of the element describes exactly: they stay checked
        SyntaxNode current = expression;
        while (current.Parent is { } parent && (parent is ParenthesizedExpressionSyntax ||
                                                parent is PostfixUnaryExpressionSyntax
                                                {
                                                    RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                                                }))
        {
            current = parent;
        }

        if (model.GetTypeSymbol(expression) is not { IsValueType: true })
        {
            return RaceSiteCheck.Checked;
        }

        var property = current.Parent is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access &&
                       access.Expression == current
            ? model.GetSymbol(access)
            : null;
        return property is IPropertySymbol { RefKind: RefKind.None } getter && !ReadsTheWholeElement(getter)
            ? RaceSiteCheck.AccessorReceiver
            : RaceSiteCheck.Checked;
    }

    // A property whose read is the whole element: a member of Nullable<T>, or of an extension block whose receiver is by value
    private static bool ReadsTheWholeElement(IPropertySymbol property) =>
        property.ContainingType is { } owner &&
        (owner.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ||
         owner is { IsExtension: true, ExtensionParameter: { RefKind: RefKind.None } });

    /// <summary>Whether <paramref name="type"/> is, or holds as an element, pointee, type argument or container, an anonymous type: it cannot be written.</summary>
    public static bool ContainsAnonymousType(ITypeSymbol type)
    {
        switch (type)
        {
            case INamedTypeSymbol { IsAnonymousType: true }:
                return true;
            case IArrayTypeSymbol array:
                return ContainsAnonymousType(array.ElementType);
            case IPointerTypeSymbol pointer:
                return ContainsAnonymousType(pointer.PointedAtType);
            case INamedTypeSymbol named:
                foreach (var argument in named.TypeArguments)
                {
                    if (ContainsAnonymousType(argument))
                    {
                        return true;
                    }
                }

                return named.ContainingType is { } outer && ContainsAnonymousType(outer);
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether the managed path writes <paramref name="node"/> differently from the user's C#: it reports an access
    /// there (<see cref="PlanLocation"/>, <see cref="ManagedRaceAtomics.Plan(InvocationExpressionSyntax, SemanticModel)"/>).
    /// </summary>
    public static bool IsReported(SyntaxNode node, SemanticModel model) => node switch
    {
        InvocationExpressionSyntax invocation when ManagedRaceAtomics.Plan(invocation, model) is not null ||
                                                   ManagedRaceAtomics.PlanVolatile(invocation, model) is not null => true,
        _ => PlanLocation(node, model) is not null
    };

    /// <summary>
    /// Whether evaluating <paramref name="expression"/> in a stack form may make the GPU thread wait for the other threads:
    /// a call of a block or grid barrier, a warp collective or an mbarrier intrinsic, or of a device function that reaches a
    /// barrier or a warp collective. A call inside a lambda or a local function is not evaluated with the expression.
    /// </summary>
    /// <remarks>
    /// [WHY] A write that waits for its value is reported after the value, in the epoch the write happens in
    /// (<c>__curius_race_assign</c>); the others are reported before it, which no thread's wait can separate from the write.
    /// </remarks>
    public static bool MayWaitOnStack(ExpressionSyntax expression, SemanticModel model)
    {
        foreach (var node in expression.DescendantNodesAndSelf(static child =>
                     child is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (node is InvocationExpressionSyntax invocation &&
                model.GetSymbol(invocation) is IMethodSymbol callee &&
                MayWaitOnStack(callee, model.Compilation))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether evaluating <paramref name="expression"/> in a stack form may make the GPU thread wait through a call that
    /// the syntax does not show: an operator or conversion that the user defined, a constructor, or a get accessor of
    /// a property or indexer that reaches a barrier or a warp collective (<see cref="MayWaitOnStack(ExpressionSyntax, SemanticModel)"/>
    /// sees only the calls the user wrote).
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="model">The semantic model of the tree that holds it.</param>
    /// <returns>Whether one of the implicit calls may wait.</returns>
    public static bool MayWaitImplicitly(ExpressionSyntax expression, SemanticModel model)
    {
        foreach (var node in expression.DescendantNodesAndSelf(static child =>
                     child is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            var operation = model.GetSafeOperation(node);
            var implicitCallee = operation switch
            {
                IBinaryOperation { OperatorMethod: { } method } => method,
                IUnaryOperation { OperatorMethod: { } method } => method,
                IConversionOperation { OperatorMethod: { } method } => method,
                ICompoundAssignmentOperation { OperatorMethod: { } method } => method,
                IIncrementOrDecrementOperation { OperatorMethod: { } method } => method,
                IObjectCreationOperation { Constructor: { } constructor } => constructor,
                IPropertyReferenceOperation { Property.GetMethod: { } getter } => getter,
                _ => null
            };
            if (implicitCallee is not null && MayWaitOnStack(implicitCallee, model.Compilation))
            {
                return true;
            }

            // The operator false or true that && or || calls on the left operand, which the binary operation does not hold:
            // it names the operator & or | only
            if (operation is IBinaryOperation
                {
                    OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr
                } conditional && OperatorMacroSyntax.FindTest(conditional) is { } truth &&
                MayWaitOnStack(truth, model.Compilation))
            {
                return true;
            }

            // The operation of an operand that converts implicitly is the operand's own: the conversion that calls the
            // user's operator is its parent (an explicit cast is the node of its own conversion and is seen above)
            if (operation is { Parent: IConversionOperation { OperatorMethod: { } conversion } } &&
                MayWaitOnStack(conversion, model.Compilation))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a call of <paramref name="callee"/> may make the GPU thread wait for the other threads in a stack form.
    /// </summary>
    /// <param name="callee">The method.</param>
    /// <param name="compilation">The compilation that holds it.</param>
    /// <returns>Whether it is a barrier, a warp collective, or reaches one.</returns>
    public static bool MayWaitOnStack(IMethodSymbol callee, Compilation compilation) =>
        SyncIntrinsicClassifier.Classify(callee).Kind is SyncIntrinsicKind.BlockBarrier or SyncIntrinsicKind.GridBarrier
            or SyncIntrinsicKind.WarpShuffle or SyncIntrinsicKind.WarpCollective or SyncIntrinsicKind.AsyncBarrier ||
        SuspensionAnalysis.IsSuspendingFunction(callee, compilation) ||
        SuspensionAnalysis.ReachesWarpShuffleOnStack(callee, compilation);

    // The shapes a location is written in: an element, a field, a dereference, a name, a call
    private static bool IsCandidate(ExpressionSyntax expression) => expression switch
    {
        ElementAccessExpressionSyntax or IdentifierNameSyntax or InvocationExpressionSyntax => true,
        // a! where it is assigned: (a!, b) = ...
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } => true,
        // this of a struct: the value of the whole instance (S Snapshot() => this)
        ThisExpressionSyntax => true,
        // c ? ref a[i] : ref b[i]: the location of the branch that is taken
        ConditionalExpressionSyntax { WhenTrue: RefExpressionSyntax, WhenFalse: RefExpressionSyntax } => true,
        MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression }
            or MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } => true,
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } => true,
        _ => false
    };

    private static bool IsNullForgiving(ExpressionSyntax expression) =>
        expression is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression };

    // An out parameter, or a field of one that is a value (p.X, p.Inner.Z): it may not be assigned yet, so it is not passed
    // by ref
    private static bool IsRootedInOutParameter(ExpressionSyntax expression, SemanticModel model)
    {
        while (true)
        {
            // Parentheses and the null-forgiving operator do not change which variable it is: (p)!, p!
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } forgiving:
                    expression = forgiving.Operand;
                    continue;
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member
                    when model.GetSymbol(member) is IFieldSymbol { IsStatic: false } &&
                         model.GetTypeSymbol(member.Expression) is { IsValueType: true }:
                    expression = member.Expression;
                    continue;
            }

            break;
        }

        return expression is IdentifierNameSyntax name &&
               model.GetSymbol(name) is IParameterSymbol { RefKind: RefKind.Out };
    }

    // The operand of nameof, typeof and sizeof is not evaluated
    private static bool IsUnevaluated(ExpressionSyntax expression)
    {
        for (var node = expression.Parent; node is not null and not StatementSyntax; node = node.Parent)
        {
            if (node is TypeOfExpressionSyntax or SizeOfExpressionSyntax or DefaultExpressionSyntax ||
                node is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// How the code uses the location <paramref name="expression"/>, from the node it sits in: the target of an
    /// assignment, of a compound assignment, of <c>++</c> or <c>--</c>, or an element of a deconstruction; a name of a
    /// location (a <c>ref</c>, <c>out</c> or <c>in</c> argument, a <c>ref</c> expression, <c>&amp;</c>, a receiver of a
    /// value type); a read in any other place.
    /// </summary>
    public static RaceUse GetUse(ExpressionSyntax expression, SemanticModel model)
    {
        SyntaxNode current = expression;
        while (current.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            current = parenthesized;
        }

        // The operand of a!: the suppression is the location where it is assigned
        if (current.Parent is PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
            } forgiving &&
            current == forgiving.Operand)
        {
            return GetUse(forgiving, model) == RaceUse.Read ? RaceUse.Read : RaceUse.None;
        }

        switch (current.Parent)
        {
            // r = ref a[i] points the reference somewhere else; it writes nothing
            case AssignmentExpressionSyntax { Right: RefExpressionSyntax } assignment when assignment.Left == current:
                return RaceUse.None;
            case AssignmentExpressionSyntax assignment when assignment.Left == current:
                return assignment.Kind() switch
                {
                    SyntaxKind.SimpleAssignmentExpression => RaceUse.Write,
                    SyntaxKind.CoalesceAssignmentExpression => RaceUse.Coalesce,
                    _ => RaceUse.Update
                };
            case PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
            }:
            case PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
            }:
                return RaceUse.Update;
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression }:
            case RefExpressionSyntax:
                return RaceUse.None;
            case ArgumentSyntax argument:
                return GetArgumentUse(argument, model);
            case MemberAccessExpressionSyntax member when member.Expression == current:
                return GetReceiverUse(member, expression, model);
            case ElementAccessExpressionSyntax element when element.Expression == current:
                return model.GetTypeSymbol(expression) is { IsValueType: true } ? RaceUse.None : RaceUse.Read;
            default:
                return RaceUse.Read;
        }
    }

    // The location is the receiver of a member. A value type that holds a field is part of the chain that the field
    // access reports; one that a method of the user's code takes by reference (an instance method, an extension with a
    // ref or in receiver) is reported in that method, which reads and writes its own this. Where the receiver is read
    // by the call itself, it is read here: the value passed to an extension with a receiver by value, the value of a
    // method or property of code outside the compilation (x.ToString()), and the copy that C# makes of a receiver that
    // cannot be changed (a readonly location) when the method is not readonly. An accessor is not a device function
    // and reports nothing of its own, so the property use reads or writes the receiver as a whole
    private static RaceUse GetReceiverUse(MemberAccessExpressionSyntax access, ExpressionSyntax receiver,
        SemanticModel model)
    {
        if (access.IsKind(SyntaxKind.PointerMemberAccessExpression) ||
            model.GetTypeSymbol(receiver) is not { IsValueType: true })
        {
            return RaceUse.Read;
        }

        return model.GetSymbol(access) switch
        {
            IFieldSymbol => RaceUse.None,
            IMethodSymbol { ReducedFrom: { } extension } => extension.Parameters[0].RefKind == RefKind.None
                ? RaceUse.Read
                : RaceUse.None,
            IMethodSymbol { DeclaringSyntaxReferences.IsEmpty: false } method =>
                !method.IsReadOnly && IsReadOnlyLocation(model.GetSafeOperation(receiver)) ? RaceUse.Read : RaceUse.None,
            // A property that returns a reference only takes the address of its field
            IPropertySymbol { RefKind: not RefKind.None } => RaceUse.None,
            IPropertySymbol property => GetPropertyUse(access, property, model.GetSafeOperation(receiver), model),
            _ => RaceUse.Read
        };
    }

    // How the code uses the property that access names: the receiver is written by a set accessor, read and written by
    // a compound assignment, ++ or --, and read by a get accessor (the variable itself where the accessor may change it)
    private static RaceUse GetPropertyUse(MemberAccessExpressionSyntax access, IPropertySymbol property,
        IOperation? receiver, SemanticModel model)
    {
        // The target of a deconstruction may be written (a.P!, o[0]) = ... or ((a.P)!, ...)
        SyntaxNode current = access;
        while (current.Parent is { } parent &&
               parent is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax
               {
                   RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
               })
        {
            current = parent;
        }

        // A set accessor that is readonly does not change its receiver, and C# lets it run on a readonly variable,
        // which a reference to write could not name: the receiver is read, by reference
        if (property.SetMethod is { IsReadOnly: true } &&
            GetReadonlySetterUse(current, property, receiver, model) is { } readonlySetterUse)
        {
            return readonlySetterUse;
        }

        return current.Parent switch
        {
            AssignmentExpressionSyntax assignment when assignment.Left == current => assignment.Kind() switch
            {
                SyntaxKind.SimpleAssignmentExpression => RaceUse.Write,
                // The setter runs only when the getter gives null
                SyntaxKind.CoalesceAssignmentExpression => RaceUse.Coalesce,
                _ => RaceUse.Update
            },
            PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
            } => RaceUse.Update,
            PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
            } => RaceUse.Update,
            ArgumentSyntax { Parent: TupleExpressionSyntax tuple } when IsDeconstructionTarget(tuple) => RaceUse.Write,
            // A get accessor that changes its receiver reads and writes the variable it works on, unless the variable is
            // readonly, where C# works on a copy
            _ when MayChangeReceiver(property.GetMethod, model.Compilation) && !IsReadOnlyLocation(receiver) =>
                RaceUse.Update,
            _ => RaceUse.Read
        };
    }

    // The use of the receiver of an assignment to a property whose set accessor is readonly: it is read by reference. The
    // get accessor that a compound assignment, ++, -- or ??= runs first may change the variable it works on (not a
    // readonly one, where C# works on a copy), which is a read and a write of it; a simple assignment and a deconstruction
    // run no getter. Null for any other use, which the caller decides as for any property
    private static RaceUse? GetReadonlySetterUse(SyntaxNode target, IPropertySymbol property, IOperation? receiver,
        SemanticModel model)
    {
        var getterChanges = MayChangeReceiver(property.GetMethod, model.Compilation) && !IsReadOnlyLocation(receiver);
        return target.Parent switch
        {
            AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment
                when assignment.Left == target => RaceUse.ReadReference,
            AssignmentExpressionSyntax assignment when assignment.Left == target =>
                getterChanges ? RaceUse.Update : RaceUse.ReadReference,
            PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
            } => getterChanges ? RaceUse.Update : RaceUse.ReadReference,
            PostfixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
            } => getterChanges ? RaceUse.Update : RaceUse.ReadReference,
            ArgumentSyntax { Parent: TupleExpressionSyntax tuple } when IsDeconstructionTarget(tuple) =>
                RaceUse.ReadReference,
            _ => null
        };
    }

    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_changesReceiver = new();

    // Whether the get accessor changes the instance it runs on. An accessor is not a device function and has no managed
    // version that reports its own accesses, so the call that reads the property reports the receiver for what the body does
    // to it. The body is scanned for what it may do: assign, step or pass by ref or out a field of its struct (a captured
    // parameter of a primary constructor is one, and so is this), a field of a field that is a value, a property of its
    // struct whose setter is not readonly, a ref to one of these, a call of a method that is not readonly on one of these
    // (or an extension with a ref receiver), and a read of a getter that does the same. What it cannot see is not reported
    // (the getter of another assembly or compilation, a call through a delegate); see the not-reported list of the pull request
    private static bool MayChangeReceiver(IMethodSymbol? getter, Compilation compilation) =>
        getter is { IsReadOnly: false, IsStatic: false, ContainingType.IsValueType: true } &&
        MayChangeReceiver(getter.OriginalDefinition, compilation, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default));

    private static bool MayChangeReceiver(IMethodSymbol getter, Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        if (getter.DeclaringSyntaxReferences.IsEmpty)
        {
            return false;
        }

        var cache = s_changesReceiver.For(compilation);
        if (cache.TryGetValue(getter, out var known))
        {
            return known;
        }

        // A getter that reads itself again (through another getter) is decided by the rest of its body
        if (!visiting.Add(getter))
        {
            return false;
        }

        var changes = ScanForChangesToThis(getter, compilation, visiting);
        visiting.Remove(getter);
        if (visiting.Count == 0)
        {
            cache[getter] = changes;
        }

        return changes;
    }

    private static bool ScanForChangesToThis(IMethodSymbol getter, Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        var type = getter.ContainingType.OriginalDefinition;
        foreach (var reference in getter.DeclaringSyntaxReferences)
        {
            var syntax = reference.GetSyntax();
            // The accessor of a struct of another compilation (a compilation reference) has a body that this one cannot bind
            if (!compilation.ContainsSyntaxTree(syntax.SyntaxTree))
            {
                return false;
            }

            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            foreach (var node in syntax.DescendantNodesAndSelf())
            {
                var changed = node switch
                {
                    AssignmentExpressionSyntax assignment => IsPartOfThis(assignment.Left, type, model),
                    PrefixUnaryExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
                    } prefix => IsPartOfThis(prefix.Operand, type, model),
                    PostfixUnaryExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
                    } postfix => IsPartOfThis(postfix.Operand, type, model),
                    // ref and out, not in: an in argument is read
                    ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
                        IsPartOfThis(argument.Expression, type, model),
                    RefExpressionSyntax reference2 => IsPartOfThis(reference2.Expression, type, model),
                    InvocationExpressionSyntax invocation => CallChangesThis(invocation, type, model),
                    IdentifierNameSyntax or MemberAccessExpressionSyntax =>
                        ReadsChangingGetterOfThis(node, type, model, compilation, visiting),
                    _ => false
                };
                if (changed)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // this, a field of the struct, a property of it with a setter that is not readonly, or a parameter of its primary
    // constructor, possibly through fields that are values (a class that a field refers to is another object)
    private static bool IsPartOfThis(ExpressionSyntax expression, INamedTypeSymbol type, SemanticModel model)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } forgiving:
                    expression = forgiving.Operand;
                    continue;
                case ThisExpressionSyntax:
                    return true;
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member
                    when model.GetTypeSymbol(member.Expression) is { IsValueType: true } &&
                         model.GetSymbol(member) is IFieldSymbol { IsStatic: false }:
                    if (member.Expression is ThisExpressionSyntax)
                    {
                        return true;
                    }

                    expression = member.Expression;
                    continue;
                // A property of a field that is a value (Inner.P), or of this (this.P): its setter may change what holds it
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } property
                    when model.GetSymbol(property) is IPropertySymbol { IsStatic: false, SetMethod.IsReadOnly: false }:
                    if (property.Expression is ThisExpressionSyntax)
                    {
                        return true;
                    }

                    if (model.GetTypeSymbol(property.Expression) is not { IsValueType: true })
                    {
                        return false;
                    }

                    expression = property.Expression;
                    continue;
            }

            return model.GetSymbol(expression) switch
            {
                IFieldSymbol { IsStatic: false } field => SameType(field.ContainingType, type),
                IPropertySymbol { IsStatic: false, SetMethod.IsReadOnly: false } property =>
                    SameType(property.ContainingType, type),
                IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } ctor } =>
                    SameType(ctor.ContainingType, type),
                _ => false
            };
        }
    }

    // A call of a method that is not readonly on this (by its name or through this), on a field of it that is a value, or an
    // extension whose receiver is a ref
    private static bool CallChangesThis(InvocationExpressionSyntax invocation, INamedTypeSymbol type, SemanticModel model)
    {
        if (model.GetSymbol(invocation) is not IMethodSymbol method)
        {
            return false;
        }

        if (method.ReducedFrom is { } extension)
        {
            return extension.Parameters[0].RefKind == RefKind.Ref &&
                   invocation.Expression is MemberAccessExpressionSyntax reducedAccess &&
                   IsPartOfThis(reducedAccess.Expression, type, model);
        }

        if (method is not { IsStatic: false, IsReadOnly: false } callee)
        {
            return false;
        }

        return callee.MethodKind == MethodKind.Ordinary && callee.ContainingType.IsValueType &&
               invocation.Expression switch
               {
                   IdentifierNameSyntax => SameType(callee.ContainingType, type),
                   MemberAccessExpressionSyntax access => IsPartOfThis(access.Expression, type, model),
                   _ => false
               };
    }

    // The name of a property of the struct whose getter changes it (this.Next, Next) where it is read
    private static bool ReadsChangingGetterOfThis(SyntaxNode node, INamedTypeSymbol type, SemanticModel model,
        Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        if (node is MemberAccessExpressionSyntax { Expression: not ThisExpressionSyntax } ||
            node.Parent is MemberAccessExpressionSyntax parent && parent.Name == node)
        {
            return false;
        }

        return model.GetSymbol(node) is IPropertySymbol { IsStatic: false, GetMethod: { } other } property &&
               SameType(property.ContainingType, type) && !other.IsReadOnly &&
               MayChangeReceiver(other.OriginalDefinition, compilation, visiting);
    }

    private static bool SameType(INamedTypeSymbol? left, INamedTypeSymbol right) =>
        left is not null && SymbolEqualityComparer.Default.Equals(left.OriginalDefinition, right.OriginalDefinition);

    // A location that C# does not let a method change, so that a call of a method that is not readonly works on a copy
    // of it: an in or ref readonly reference, a ref readonly local or return, an element of a ReadOnlySpan, a readonly
    // field, and a field of any of these
    private static bool IsReadOnlyLocation(IOperation? operation) => operation switch
    {
        IParenthesizedOperation parenthesized => IsReadOnlyLocation(parenthesized.Operand),
        IParameterReferenceOperation { Parameter.RefKind: RefKind.In or RefKind.RefReadOnlyParameter } => true,
        ILocalReferenceOperation { Local.RefKind: RefKind.RefReadOnly } => true,
        IPropertyReferenceOperation { Property.RefKind: RefKind.RefReadOnly } => true,
        IInvocationOperation { TargetMethod.RefKind: RefKind.RefReadOnly } => true,
        IFieldReferenceOperation field => field.Field.IsReadOnly ||
                                          field.Instance is { Type.IsValueType: true } instance &&
                                          IsReadOnlyLocation(instance),
        IInlineArrayAccessOperation inline => IsReadOnlyLocation(inline.Instance),
        // c ? ref in1 : ref in2 is a readonly reference when a branch is one; with a constant condition only the branch
        // that is selected counts, as in Roslyn
        IConditionalOperation { IsRef: true, Condition.ConstantValue: { HasValue: true, Value: bool selected } } constant =>
            IsReadOnlyLocation(selected ? constant.WhenTrue : constant.WhenFalse),
        IConditionalOperation { IsRef: true } conditional => IsReadOnlyLocation(conditional.WhenTrue) ||
                                                             conditional.WhenFalse is { } whenFalse &&
                                                             IsReadOnlyLocation(whenFalse),
        IImplicitIndexerReferenceOperation { Instance.Type.Name: "ReadOnlySpan" } => true,
        // this in a readonly member (or a readonly struct) cannot be passed by ref: a call that changes it works on a copy
        IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } instance =>
            instance.SemanticModel?.GetEnclosingSymbol(instance.Syntax.SpanStart) is IMethodSymbol { IsReadOnly: true },
        _ => false
    };

    private static RaceUse GetArgumentUse(ArgumentSyntax argument, SemanticModel model)
    {
        if (!argument.RefKindKeyword.IsKind(SyntaxKind.None))
        {
            return RaceUse.None;
        }

        // An element of a deconstruction target: (a[i], a[j]) = ...
        if (argument.Parent is TupleExpressionSyntax tuple)
        {
            return IsDeconstructionTarget(tuple) ? RaceUse.Write : RaceUse.Read;
        }

        // A variable passed to an in or ref readonly parameter without a keyword is passed by reference
        return model.GetSafeOperation(argument.Expression)?.Parent is IArgumentOperation
        {
            Parameter.RefKind: RefKind.In or RefKind.RefReadOnlyParameter
        }
            ? RaceUse.None
            : RaceUse.Read;
    }

    private static bool IsDeconstructionTarget(TupleExpressionSyntax tuple)
    {
        SyntaxNode current = tuple;
        while (current.Parent is ParenthesizedExpressionSyntax or ArgumentSyntax or TupleExpressionSyntax)
        {
            current = current.Parent;
        }

        return current.Parent is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment &&
               assignment.Left == current;
    }

    // The type of the location that the node names; null when the node is not one
    private static ITypeSymbol? GetLocationType(ExpressionSyntax expression, SemanticModel model)
    {
        switch (expression)
        {
            case PrefixUnaryExpressionSyntax:
                return model.GetTypeSymbol(expression);
            case ElementAccessExpressionSyntax element:
                return model.GetTypeSymbol(element.Expression) is IPointerTypeSymbol
                    ? model.GetTypeSymbol(expression)
                    : GetElementType(model.GetSafeOperation(expression));
            case IdentifierNameSyntax name:
                return GetNameLocationType(name, model);
            case InvocationExpressionSyntax invocation:
                return model.GetSymbol(invocation) is IMethodSymbol { RefKind: not RefKind.None } method
                    ? method.ReturnType
                    : null;
            case PostfixUnaryExpressionSyntax forgiving:
                return GetLocationType(forgiving.Operand, model);
            case ThisExpressionSyntax:
                // In a constructor this may not be assigned yet
                return model.GetSafeOperation(expression) is IInstanceReferenceOperation
                       {
                           ReferenceKind: InstanceReferenceKind.ContainingTypeInstance,
                           Type: { IsValueType: true } thisType
                       } &&
                       expression.FirstAncestorOrSelf<BaseMethodDeclarationSyntax>() is not ConstructorDeclarationSyntax
                    ? thisType
                    : null;
            case ConditionalExpressionSyntax:
                return model.GetSafeOperation(expression) is IConditionalOperation { IsRef: true } conditional
                    ? conditional.Type
                    : null;
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression }:
                return model.GetSafeOperation(expression) is IFieldReferenceOperation { Field.IsStatic: false } pointerField
                    ? pointerField.Type
                    : null;
            case MemberAccessExpressionSyntax:
                return GetMemberLocationType(model.GetSafeOperation(expression));
            default:
                return null;
        }
    }

    private static ITypeSymbol? GetElementType(IOperation? operation) => operation switch
    {
        IArrayElementReferenceOperation element => element.Type,
        IPropertyReferenceOperation { Property: { IsIndexer: true, RefKind: not RefKind.None } property } =>
            property.Type,
        IInlineArrayAccessOperation inline when IsMemoryLocation(inline.Instance) => inline.Type,
        // a[^1] of an array or a span: an element, where a range makes a slice
        IImplicitIndexerReferenceOperation
        {
            Argument.Type.Name: "Index",
            Instance.Type: IArrayTypeSymbol or { Name: "Span" or "ReadOnlySpan" }
        } indexer => indexer.Type,
        _ => null
    };

    private static ITypeSymbol? GetMemberLocationType(IOperation? operation) => operation switch
    {
        IFieldReferenceOperation { Field: { IsStatic: false, IsConst: false } } field
            when IsFieldOfMemory(field) => field.Type,
        IPropertyReferenceOperation { Property: { IsIndexer: false, RefKind: not RefKind.None } property } =>
            property.Type,
        _ => null
    };

    // A name that is a location: a ref local, a ref, in or out parameter, or a field of this of a struct
    private static ITypeSymbol? GetNameLocationType(IdentifierNameSyntax name, SemanticModel model)
    {
        if (name.Parent is NameColonSyntax or NameEqualsSyntax or MemberBindingExpressionSyntax or QualifiedNameSyntax ||
            name.Parent is MemberAccessExpressionSyntax member && member.Name == name ||
            name.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } initializer &&
            initializer.Left == name)
        {
            return null;
        }

        return model.GetSymbol(name) switch
        {
            ILocalSymbol { RefKind: not RefKind.None, IsConst: false } local => local.Type,
            IParameterSymbol { RefKind: not RefKind.None } parameter => parameter.Type,
            IFieldSymbol { IsStatic: false, IsConst: false, ContainingType.IsValueType: true } field
                when model.GetSafeOperation(name) is IFieldReferenceOperation
                {
                    Instance: IInstanceReferenceOperation
                    {
                        IsImplicit: true,
                        ReferenceKind: InstanceReferenceKind.ContainingTypeInstance
                    }
                } => field.Type,
            _ => null
        };
    }

    // A field of a value that lives in memory: of a pointer, or of a variable that is one (a[i].f, r.f, this.f)
    private static bool IsFieldOfMemory(IFieldReferenceOperation field)
    {
        if (field.Syntax is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression })
        {
            return true;
        }

        return field.Instance is { Type.IsValueType: true } instance && IsMemoryLocation(instance);
    }

    /// <summary>
    /// Whether <paramref name="operation"/> is a variable that other threads can see, or part of one: not a local or a
    /// by-value parameter, which only the running thread sees.
    /// </summary>
    public static bool IsMemoryLocation(IOperation? operation) => operation switch
    {
        IArrayElementReferenceOperation => true,
        IPropertyReferenceOperation { Property.RefKind: not RefKind.None } => true,
        IInvocationOperation { TargetMethod.RefKind: not RefKind.None } => true,
        IConditionalOperation { IsRef: true } => true,
        ILocalReferenceOperation { Local: { RefKind: not RefKind.None, IsConst: false } } => true,
        IParameterReferenceOperation { Parameter.RefKind: not RefKind.None } => true,
        IInstanceReferenceOperation
        {
            ReferenceKind: InstanceReferenceKind.ContainingTypeInstance,
            Type.IsValueType: true
        } => true,
        IParenthesizedOperation parenthesized => IsMemoryLocation(parenthesized.Operand),
        IFieldReferenceOperation { Field: { IsStatic: false, IsConst: false } } field => IsFieldOfMemory(field),
        IInlineArrayAccessOperation inline => IsMemoryLocation(inline.Instance),
        IImplicitIndexerReferenceOperation { Instance.Type: IArrayTypeSymbol } => true,
        _ => IsPointerDereference(operation)
    };

    // *p and p[i]: Roslyn gives them no operation of their own in the versions that run the generator
    private static bool IsPointerDereference(IOperation? operation) => operation?.Syntax switch
    {
        PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } => true,
        ElementAccessExpressionSyntax access =>
            operation.SemanticModel?.GetTypeInfo(access.Expression).Type is IPointerTypeSymbol,
        _ => false
    };

    // [WHY] C# checks the element of a simple assignment after the right side (C# spec 12.21.2); taking the reference
    // first checks it before. The two differ when the right side writes memory (the write is kept before the
    // exception) or may throw (a division by zero comes before an index out of range, a null array after it), so then
    // the write takes its element and its value together and reports after both
    private static SpecialType GetOrderedStoreIndexType(ExpressionSyntax target, SemanticModel model)
    {
        SyntaxNode current = target;
        while (current.Parent is ParenthesizedExpressionSyntax)
        {
            current = current.Parent;
        }

        if (target is not ElementAccessExpressionSyntax element ||
            current.Parent is not AssignmentExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleAssignmentExpression
            } assignment ||
            assignment.Left != current ||
            model.GetSafeOperation(element) is not IArrayElementReferenceOperation
            {
                Indices: [{ Type.SpecialType: var indexType }]
            } ||
            indexType is not (SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
                or SpecialType.System_UInt64 or SpecialType.System_UIntPtr))
        {
            return SpecialType.None;
        }

        // The value is judged in the tree of the user's source, where its effects are known. One that cannot be mapped
        // back is a temporary of the lowering (a name) or is taken to interfere
        if (!model.TryGetOriginalNode(assignment.Right, out var value, out var valueModel))
        {
            return assignment.Right.UnwrapParentheses() is IdentifierNameSyntax or LiteralExpressionSyntax
                ? SpecialType.None
                : indexType;
        }

        return value is not ExpressionSyntax valueExpression ||
               ExpressionEffects.Of(valueExpression, valueModel) is { MayThrow: true } or { Writes.Memory: true }
            ? indexType
            : SpecialType.None;
    }
}
