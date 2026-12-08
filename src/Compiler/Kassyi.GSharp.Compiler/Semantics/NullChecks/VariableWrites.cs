namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// Whether code of the member that declares a local or a parameter can change it after its declaration: an assignment
/// (also of one of its fields, or in a tuple), an increment, a <c>ref</c> / <c>out</c> argument, a <c>ref</c> or address
/// taken of it or of one of its fields, or a call of a struct member that is not readonly on it. Lambdas and local
/// functions of the member are included. An element of an array the variable holds is not the variable.
/// </summary>
/// <remarks>
/// <see cref="IsWritten"/> answers for the null-check proofs. <see cref="FindChanges"/> is the stricter question of the
/// lambda capture: whether the variable can differ from the value it had at its declaration, which also counts the reads
/// that may write (a getter or an indexer of a struct that is not readonly, a member of a type parameter, a call that returns
/// a reference into the struct), the elements of a struct that is an inline array, and the implicit
/// <c>Dispose()</c> of a <c>using</c> variable.
/// </remarks>
internal static class VariableWrites
{
    private static readonly PerCompilationSymbolCache<ISymbol, bool> s_written = new();
    private static readonly PerCompilationSymbolCache<ISymbol, VariableChanges> s_changes = new();

    /// <summary>Whether <paramref name="variable"/> may change after its declaration.</summary>
    public static bool IsWritten(ISymbol variable, Compilation compilation)
    {
        return s_written.For(compilation).GetOrAdd(variable, v => FindWrite(v, compilation));
    }

    /// <summary>
    /// The nodes of the member of <paramref name="variable"/> that may change it after its declaration, in the strict
    /// sense of the remarks; an empty array when none can.
    /// </summary>
    public static VariableChanges FindChanges(ISymbol variable, Compilation compilation)
    {
        return s_changes.For(compilation).GetOrAdd(variable, v => CollectChanges(v, compilation));
    }

    private static VariableChanges CollectChanges(ISymbol variable, Compilation compilation)
    {
        var owner = variable.ContainingSymbol.GetDeclaringMember();
        if (owner is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            // The member is unknown: treat the variable as changed
            return new VariableChanges(IsUnknown: true, []);
        }

        var changes = ImmutableArray.CreateBuilder<SyntaxNode>();
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            foreach (var node in declaration.DescendantNodes())
            {
                if (WritesVariable(node, variable, model, strict: true) || ChangesVariableStrictly(node, variable, model))
                {
                    changes.Add(node);
                }
            }
        }

        if (IsUsingVariableWithWritingDispose(variable))
        {
            changes.Add(variable.DeclaringSyntaxReferences[0].GetSyntax());
        }

        return new VariableChanges(IsUnknown: false, changes.ToImmutable());
    }

    private static bool FindWrite(ISymbol variable, Compilation compilation)
    {
        var owner = variable.ContainingSymbol.GetDeclaringMember();
        if (owner is not IMethodSymbol { DeclaringSyntaxReferences.Length: > 0 } method)
        {
            return true;
        }

        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
            foreach (var node in declaration.DescendantNodes())
            {
                if (WritesVariable(node, variable, model))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool WritesVariable(SyntaxNode node, ISymbol variable, SemanticModel model, bool strict = false) => node switch
    {
        AssignmentExpressionSyntax assignment => TargetsVariable(assignment.Left, variable, model, strict),
        PrefixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression or
            (int)SyntaxKind.AddressOfExpression
        } prefix => TargetsVariable(prefix.Operand, variable, model, strict),
        PostfixUnaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
        } postfix => TargetsVariable(postfix.Operand, variable, model, strict),
        ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword } argument =>
            TargetsVariable(argument.Expression, variable, model, strict),
        RefExpressionSyntax refExpression => TargetsVariable(refExpression.Expression, variable, model, strict),
        // A struct member that is not readonly may write the fields of its receiver
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation =>
            model.GetSymbol(invocation) is IMethodSymbol { IsStatic: false, IsReadOnly: false, ContainingType.IsValueType: true } &&
            TargetsVariable(member.Expression, variable, model, strict),
        _ => false
    };

    // The nodes that only the strict question counts
    private static bool ChangesVariableStrictly(SyntaxNode node, ISymbol variable, SemanticModel model)
    {
        switch (node)
        {
            // A getter of a struct that is not readonly may write the struct: v.P
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } member:
                return model.GetSymbol(member) is IPropertySymbol { IsStatic: false, GetMethod.IsReadOnly: false } property &&
                       property.ContainingType.IsValueType &&
                       TargetsVariable(member.Expression, variable, model, strictElements: true);
            // A getter or a ref-returning indexer of a struct: v[i]
            case ElementAccessExpressionSyntax element:
                return model.GetSymbol(element) is IPropertySymbol { IsStatic: false } indexer &&
                       indexer.ContainingType.IsValueType &&
                       (indexer.ReturnsByRef || indexer.GetMethod is { IsReadOnly: false }) &&
                       TargetsVariable(element.Expression, variable, model, strictElements: true);
            // An inline array that becomes a writable Span
            case IdentifierNameSyntax identifier:
                return identifier.Identifier.ValueText == variable.Name &&
                       model.GetTypeInfo(identifier) is { Type: INamedTypeSymbol { IsValueType: true } source } info &&
                       source.HasAttribute(KnownAttributes.InlineArray) &&
                       info.ConvertedType is INamedTypeSymbol { Name: TypeConstants.SpanType } span && span.ContainingNamespace.IsSystemNamespace() &&
                       model.GetSymbol(identifier).IsEqualTo(variable);
            case InvocationExpressionSyntax invocation:
                return InvocationChangesVariable(invocation, variable, model, strictElements: true);
            case ArgumentSyntax argument:
                // A value passed as in (or by default to an in parameter) of a call that returns a writable reference
                // is the source of a reference that the caller may write through
                return argument.Parent?.Parent is InvocationExpressionSyntax call &&
                       model.GetSymbol(call) is IMethodSymbol { ReturnsByRef: true } callee &&
                       (argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword) ||
                        (argument.RefKindKeyword.IsKind(SyntaxKind.None) &&
                         FindParameterOf(callee, call, argument) is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter })) &&
                       TargetsVariable(argument.Expression, variable, model, strictElements: true);
            default:
                return false;
        }
    }

    private static bool InvocationChangesVariable(InvocationExpressionSyntax invocation, ISymbol variable, SemanticModel model,
        bool strictElements)
    {
        if (model.GetSymbol(invocation) is not IMethodSymbol method)
        {
            return false;
        }

        // v.M() where M is declared on a type parameter, returns a reference into the struct, or is a reduced extension
        // method that takes its receiver by ref (a member of an extension block included)
        if (invocation.Expression is MemberAccessExpressionSyntax member)
        {
            var receiverType = model.GetTypeInfo(member.Expression).Type;
            var changesReceiver =
                (receiverType is ITypeParameterSymbol && !method.IsReadOnly) ||
                (!method.IsStatic && method.ReturnsByRef && method.ContainingType.IsValueType) ||
                method.ReducedFrom is { Parameters: [{ RefKind: RefKind.Ref }, ..] } ||
                (!method.IsStatic && ExtensionBlocks.IsExtensionBlock(method.ContainingType) && receiverType is { IsValueType: true });
            return changesReceiver && TargetsVariable(member.Expression, variable, model, strictElements);
        }

        return false;
    }

    private static IParameterSymbol? FindParameterOf(IMethodSymbol method, InvocationExpressionSyntax call, ArgumentSyntax argument)
    {
        var arguments = call.ArgumentList.Arguments;
        var index = arguments.IndexOf(argument);
        if (index < 0)
        {
            return null;
        }

        if (argument.NameColon is { } named)
        {
            return method.Parameters
                .AsStackEnumerable()
                .FirstOrDefault(named.Name.Identifier.ValueText, static (p, name) => p.Name == name);
        }

        return index < method.Parameters.Length ? method.Parameters[index] : null;
    }

    // A using variable of a struct whose Dispose is not readonly: the end of the scope writes it
    private static bool IsUsingVariableWithWritingDispose(ISymbol variable)
    {
        if (variable is not ILocalSymbol { Type: { IsValueType: true } type } ||
            variable.DeclaringSyntaxReferences.Length == 0 ||
            variable.DeclaringSyntaxReferences[0].GetSyntax() is not VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration })
        {
            return false;
        }

        var isUsing = declaration.Parent is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 } or UsingStatementSyntax;
        return isUsing &&
               (type.GetMembers("Dispose")
                    .AsStackEnumerable()
                    .Any(static m => m is IMethodSymbol { Parameters.Length: 0, IsStatic: false, IsReadOnly: false }) ||
                IsDisposeImplementedWithoutReadonly(type));
    }

    // The explicit implementation of IDisposable.Dispose is named after the interface, so the members above miss it
    private static bool IsDisposeImplementedWithoutReadonly(ITypeSymbol type)
    {
        foreach (var contract in type.AllInterfaces)
        {
            if (contract.SpecialType != SpecialType.System_IDisposable)
            {
                continue;
            }

            foreach (var member in contract.GetMembers("Dispose"))
            {
                if (type.FindImplementationForInterfaceMember(member) is IMethodSymbol { IsReadOnly: false })
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether target is the variable or a chain of fields from it (a tuple names each of its elements)
    private static bool TargetsVariable(ExpressionSyntax target, ISymbol variable, SemanticModel model, bool strictElements = false)
    {
        target = target.UnwrapParentheses();
        if (target is TupleExpressionSyntax tuple)
        {
            foreach (var argument in tuple.Arguments)
            {
                if (TargetsVariable(argument.Expression, variable, model, strictElements))
                {
                    return true;
                }
            }

            return false;
        }

        while (true)
        {
            if (target is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access)
            {
                target = access.Expression.UnwrapParentheses();
            }
            else if (strictElements && target is ElementAccessExpressionSyntax element &&
                     model.GetTypeInfo(element.Expression).Type is { IsValueType: true } elementOwner &&
                     !elementOwner.IsArrayLikeType() && elementOwner is not IPointerTypeSymbol)
            {
                // An element of a struct (its indexer, an inline array) is part of the variable; an element of an
                // array or a span is not
                target = element.Expression.UnwrapParentheses();
            }
            else
            {
                break;
            }
        }

        return target is IdentifierNameSyntax identifier &&
               identifier.Identifier.ValueText == variable.Name &&
               model.GetSymbol(identifier).IsEqualTo(variable);
    }
}
